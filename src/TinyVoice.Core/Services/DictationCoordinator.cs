using System.Diagnostics;
using System.Threading.Channels;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;

namespace TinyVoice.Core.Services;

/// <summary>
/// Central state machine orchestrating global hotkeys, microphone capture,
/// offline TinyASR streaming sessions, optional TinyLID auto-selection,
/// live partial previews, text injection, sound cues, and history recording.
/// </summary>
public sealed class DictationCoordinator : IDisposable
{
    private readonly ISpeechEngine _engine;
    private readonly ILanguageDetector _languageDetector;
    private readonly IModelRepository _modelRepository;
    private readonly IAudioCaptureService _audioCapture;
    private readonly ITextInjector _textInjector;
    private readonly ISettingsStore _settingsStore;
    private readonly IHistoryStore _historyStore;
    private readonly ISoundCueService _soundCues;

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private AppSettings _settings;

    private CancellationTokenSource? _sessionCts;
    private Channel<float[]>? _audioChannel;
    private Task? _workerTask;
    private Stopwatch? _sessionStopwatch;
    private nint _targetWindowHandle;
    private string? _targetWindowTitle;
    private volatile bool _cancelRequested;
    private bool _isRightToLeftHint;
    private string _sessionCommitted = string.Empty;
    private string _sessionPartial = string.Empty;
    private string _lastInjectedText = string.Empty;
    private bool _injectedAnyInSession;
    private string _currentLanguage = string.Empty;
    private bool _disposed;

    public DictationState State { get; private set; } = DictationState.NoModel;
    public string StatusMessage { get; private set; } = "Download a speech model to start dictating.";
    public string? LastError { get; private set; }
    public string CommittedText => _sessionCommitted;
    public string PartialText => _sessionPartial;
    public string CurrentLanguage => _currentLanguage;
    public float InputLevel { get; private set; }
    public string? TargetWindowTitle => _targetWindowTitle;
    public bool IsRightToLeft => _isRightToLeftHint || TextFormatter.IsRightToLeft(_sessionCommitted + _sessionPartial);
    public LoadedModelInfo? LoadedModel => _engine.LoadedModel;
    public AppSettings Settings => _settings;
    public TimeSpan Elapsed => _sessionStopwatch?.Elapsed ?? TimeSpan.Zero;

    /// <summary>
    /// Supplies the main window handle of TinyVoice itself so button-triggered sessions
    /// inside the app don't accidentally inject keystrokes over our own controls.
    /// </summary>
    public Func<nint>? OwnWindowHandleProvider { get; set; }

    public event EventHandler? StateChanged;
    public event EventHandler? TranscriptChanged;
    public event EventHandler<float>? InputLevelChanged;
    public event EventHandler<InjectionResult>? TextInjected;
    public event EventHandler<DictationHistoryEntry>? HistoryEntryAdded;

    public DictationCoordinator(
        ISpeechEngine engine,
        ILanguageDetector languageDetector,
        IModelRepository modelRepository,
        IAudioCaptureService audioCapture,
        ITextInjector textInjector,
        ISettingsStore settingsStore,
        IHistoryStore historyStore,
        ISoundCueService soundCues)
    {
        _engine = engine;
        _languageDetector = languageDetector;
        _modelRepository = modelRepository;
        _audioCapture = audioCapture;
        _textInjector = textInjector;
        _settingsStore = settingsStore;
        _historyStore = historyStore;
        _soundCues = soundCues;
        _settings = _settingsStore.Load();

        _audioCapture.AudioChunkAvailable += OnAudioChunkAvailable;
        _audioCapture.InputLevelChanged += OnAudioInputLevelChanged;
        _audioCapture.CaptureError += OnAudioCaptureError;
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        _settingsStore.Save(settings);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_settings.CustomModelsDirectory))
        {
            _modelRepository.SetModelsDirectory(_settings.CustomModelsDirectory);
        }

        if (!_engine.IsNativeLibraryAvailable)
        {
            SetState(DictationState.Error, "Native tinyasr.dll not found. Run native/build-native.ps1 to compile it.");
            return;
        }

        var installed = _modelRepository.GetInstalledModels();
        if (!installed.ContainsKey(LanguageCatalog.VadModelId))
        {
            SetState(DictationState.NoModel, "No model installed yet. Open Models to download a language pack.");
            return;
        }

        var targetModelId = _settings.ActiveModelId;
        if (string.IsNullOrWhiteSpace(targetModelId) || !installed.ContainsKey(targetModelId))
        {
            var firstSpeech = _modelRepository.GetCatalog()
                .FirstOrDefault(e => e.Kind == ModelArtifactKind.SpeechModel && installed.ContainsKey(e.Id));
            targetModelId = firstSpeech?.Id;
        }

        if (string.IsNullOrWhiteSpace(targetModelId))
        {
            SetState(DictationState.NoModel, "No speech model installed yet. Open Models to download a language pack.");
            return;
        }

        await LoadModelAsync(targetModelId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> LoadModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State is DictationState.Listening or DictationState.Finalizing)
            {
                await StopInternalAsync(cancel: true).ConfigureAwait(false);
            }

            if (!_engine.IsNativeLibraryAvailable)
            {
                LastError = "Native tinyasr.dll is missing.";
                SetState(DictationState.Error, LastError);
                return false;
            }

            var catalog = _modelRepository.GetCatalog();
            var entry = catalog.FirstOrDefault(e => e.Id.Equals(modelId, StringComparison.OrdinalIgnoreCase));
            var modelFile = _modelRepository.GetInstalled(modelId);
            var vadFile = _modelRepository.GetInstalled(LanguageCatalog.VadModelId);

            if (entry is null || modelFile is null)
            {
                SetState(DictationState.NoModel, "Selected model is not installed.");
                return false;
            }

            if (vadFile is null)
            {
                SetState(DictationState.NoModel, "Silero VAD component is missing. Download it in Models.");
                return false;
            }

            LastError = null;
            SetState(DictationState.LoadingModel, $"Loading {entry.DisplayName}…");

            var paraPath = _settings.UseTinyParParagraphs
                ? _modelRepository.GetInstalled(LanguageCatalog.TinyParModelId)?.LocalPath
                : null;

            var threads = _settings.ResolveThreadCount();
            var info = await _engine.LoadModelAsync(entry, modelFile.LocalPath, vadFile.LocalPath, paraPath, threads, cancellationToken)
                .ConfigureAwait(false);

            // Optionally load TinyLID for multilingual packs
            if (_settings.UseTinyLidAutoSelect && entry.IsMultilingual)
            {
                var lidFile = _modelRepository.GetInstalled(LanguageCatalog.TinyLidModelId);
                if (lidFile is not null)
                {
                    try
                    {
                        await _languageDetector.LoadAsync(lidFile.LocalPath, vadFile.LocalPath, Math.Min(threads, 2), cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        // TinyLID is optional; continue smoothly without it.
                    }
                }
            }
            else
            {
                _languageDetector.Unload();
            }

            _settings.ActiveModelId = entry.Id;
            if (!string.Equals(_settings.ActiveLanguageCode, "auto", StringComparison.OrdinalIgnoreCase)
                && !info.Languages.Any(l => l.Equals(_settings.ActiveLanguageCode, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.ActiveLanguageCode = "auto";
            }
            _settingsStore.Save(_settings);

            _currentLanguage = _settings.ActiveLanguageCode.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? info.Languages.FirstOrDefault() ?? string.Empty
                : _settings.ActiveLanguageCode;
            _isRightToLeftHint = entry.ContainsRightToLeft && TextFormatter.IsRightToLeftLanguage(_currentLanguage);

            SetState(DictationState.Idle, $"Ready · {entry.DisplayName}");
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            SetState(DictationState.Error, $"Failed to load model: {ex.Message}");
            return false;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task ToggleDictationAsync()
    {
        if (State == DictationState.Listening)
        {
            await StopDictationAsync().ConfigureAwait(false);
        }
        else if (State is DictationState.Idle or DictationState.Error && _engine.LoadedModel is not null)
        {
            await StartDictationAsync().ConfigureAwait(false);
        }
        else if (_engine.LoadedModel is null)
        {
            if (_settings.EnableSoundCues) _soundCues.PlayError();
            SetState(DictationState.NoModel, "Download and activate a model first.");
        }
    }

    public async Task StartDictationAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State == DictationState.Listening)
            {
                return;
            }

            if (_engine.LoadedModel is null)
            {
                if (_settings.EnableSoundCues) _soundCues.PlayError();
                SetState(DictationState.NoModel, "No speech model is loaded. Open Models to install one.");
                return;
            }

            // Capture the active destination window BEFORE starting anything else.
            _targetWindowHandle = _textInjector.GetForegroundWindowHandle();
            _targetWindowTitle = _textInjector.GetWindowTitle(_targetWindowHandle);

            _cancelRequested = false;
            _sessionCommitted = string.Empty;
            _sessionPartial = string.Empty;
            _lastInjectedText = string.Empty;
            _injectedAnyInSession = false;
            LastError = null;
            TranscriptChanged?.Invoke(this, EventArgs.Empty);

            _sessionCts = new CancellationTokenSource();
            _audioChannel = Channel.CreateBounded<float[]>(new BoundedChannelOptions(256)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });

            // Start microphone immediately so the very first syllable is never clipped.
            _audioCapture.Start(_settings.SelectedMicrophoneId, _settings.InputGain);
            _sessionStopwatch = Stopwatch.StartNew();

            if (_settings.EnableSoundCues)
            {
                _soundCues.PlayStart();
            }

            var langs = ResolveAllowedLanguages();
            var startLang = langs is { Count: 1 } ? langs[0] : _currentLanguage;
            var beam = Math.Clamp(_settings.BeamWidth, 1, 8);
            var lowCpu = _settings.LowCpuMode;
            var channel = _audioChannel;
            var ct = _sessionCts.Token;

            SetState(DictationState.Listening, "Listening…");

            _workerTask = Task.Run(() => RunSessionLoopAsync(channel, langs, startLang, beam, lowCpu, ct));
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            SafeStopAudio();
            if (_settings.EnableSoundCues) _soundCues.PlayError();
            SetState(DictationState.Error, $"Microphone error: {ex.Message}");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopDictationAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopInternalAsync(cancel: false).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task CancelDictationAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopInternalAsync(cancel: true).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task StopInternalAsync(bool cancel)
    {
        if (State is not (DictationState.Listening or DictationState.Finalizing))
        {
            return;
        }

        _cancelRequested = cancel;
        SafeStopAudio();
        _audioChannel?.Writer.TryComplete();

        if (!cancel)
        {
            SetState(DictationState.Finalizing, "Finalizing…");
            if (_settings.EnableSoundCues) _soundCues.PlayStop();
        }
        else
        {
            _sessionCts?.Cancel();
        }

        if (_workerTask is not null)
        {
            try
            {
                await _workerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on cancel
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            _workerTask = null;
        }

        _sessionStopwatch?.Stop();
        InputLevel = 0f;
        InputLevelChanged?.Invoke(this, 0f);
        _sessionCts?.Dispose();
        _sessionCts = null;
        _audioChannel = null;

        if (!cancel && !string.IsNullOrEmpty(LastError))
        {
            SetState(DictationState.Error, $"Dictation error: {LastError}");
        }
        else if (_engine.LoadedModel is not null)
        {
            SetState(DictationState.Idle, cancel
                ? "Dictation cancelled."
                : $"Ready · {_engine.LoadedModel.DisplayName}");
        }
        else
        {
            SetState(DictationState.NoModel, "No speech model loaded.");
        }
    }

    private sealed class SessionRuntimeState
    {
        public string? LastReplaceText { get; set; }
        public bool HasInsertedAnyText { get; set; }
    }

    private async Task RunSessionLoopAsync(
        Channel<float[]> channel,
        IReadOnlyList<string>? allowedLanguages,
        string? startLanguage,
        int beam,
        bool lowCpu,
        CancellationToken ct)
    {
        ISpeechSession? session = null;
        var runState = new SessionRuntimeState();

        try
        {
            // Optional TinyLID quick language hint if multilingual pack + user chose Auto + lid model loaded.
            var prebuffer = new List<float[]>();
            var prebufferSamples = 0;
            var useLid = _settings.UseTinyLidAutoSelect
                         && _languageDetector.IsLoaded
                         && (allowedLanguages is null || allowedLanguages.Count > 1)
                         && (_engine.LoadedModel?.Languages.Count ?? 0) > 1;

            if (useLid)
            {
                var lidTargetSamples = 16_000 * 2; // 2 s of speech/audio is enough for a quick hint
                while (prebufferSamples < lidTargetSamples && await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                {
                    while (channel.Reader.TryRead(out var chunk))
                    {
                        prebuffer.Add(chunk);
                        prebufferSamples += chunk.Length;
                        if (prebufferSamples >= lidTargetSamples)
                        {
                            break;
                        }
                    }
                }

                if (!ct.IsCancellationRequested && prebufferSamples > 0)
                {
                    var flat = FlattenChunks(prebuffer, prebufferSamples);
                    var candidateLangs = allowedLanguages ?? _engine.LoadedModel!.Languages;
                    var detected = _languageDetector.DetectLanguage(flat, candidateLangs);
                    if (!string.IsNullOrEmpty(detected))
                    {
                        startLanguage = detected;
                        _currentLanguage = detected;
                        _isRightToLeftHint = TextFormatter.IsRightToLeftLanguage(detected);
                    }
                }
            }

            session = _engine.CreateSession(allowedLanguages, startLanguage, beam, lowCpu);
            _currentLanguage = session.CurrentLanguage;
            _isRightToLeftHint = TextFormatter.IsRightToLeftLanguage(_currentLanguage);

            foreach (var buffered in prebuffer)
            {
                if (ct.IsCancellationRequested) return;
                var events = session.Push(buffered);
                await HandleSessionEventsAsync(events, isFinalFinish: false, runState, ct)
                    .ConfigureAwait(false);
            }
            prebuffer.Clear();

            while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out var chunk))
                {
                    if (ct.IsCancellationRequested) return;
                    var events = session.Push(chunk);
                    await HandleSessionEventsAsync(events, isFinalFinish: false, runState, ct)
                        .ConfigureAwait(false);
                }
            }

            if (_cancelRequested || ct.IsCancellationRequested)
            {
                return;
            }

            var finalEvents = session.Finish();
            await HandleSessionEventsAsync(finalEvents, isFinalFinish: true, runState, CancellationToken.None)
                .ConfigureAwait(false);

            var finalTranscript = (runState.LastReplaceText ?? _sessionCommitted).Trim();
            _sessionPartial = string.Empty;
            _sessionCommitted = finalTranscript;
            TranscriptChanged?.Invoke(this, EventArgs.Empty);

            if (!string.IsNullOrEmpty(finalTranscript))
            {
                if (_settings.InsertTiming == DictationInsertTiming.OnStop)
                {
                    await InjectChunkAsync(finalTranscript, isFinalFlush: true, CancellationToken.None).ConfigureAwait(false);
                }
                else if (_settings.InjectionMode == TextInjectionMode.ClipboardOnly)
                {
                    _textInjector.CopyToClipboard(finalTranscript);
                    TextInjected?.Invoke(this, new InjectionResult(true, "Clipboard"));
                }

                if (_settings.SaveHistory)
                {
                    var historyEntry = new DictationHistoryEntry
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        TimestampUtc = DateTimeOffset.UtcNow,
                        Text = finalTranscript,
                        ModelId = _engine.LoadedModel?.ModelId ?? string.Empty,
                        LanguageCode = _currentLanguage,
                        DurationSeconds = _sessionStopwatch?.Elapsed.TotalSeconds ?? 0,
                        TargetAppTitle = _targetWindowTitle
                    };
                    _historyStore.Append(historyEntry, _settings.MaxHistoryEntries);
                    HistoryEntryAdded?.Invoke(this, historyEntry);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled intentionally
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (_settings.EnableSoundCues) _soundCues.PlayError();
            TextInjected?.Invoke(this, new InjectionResult(false, "Session", ex.Message));
        }
        finally
        {
            session?.Dispose();
        }
    }

    private async Task HandleSessionEventsAsync(
        IReadOnlyList<SpeechSessionEvent> events,
        bool isFinalFinish,
        SessionRuntimeState runState,
        CancellationToken ct)
    {
        if (events.Count == 0)
        {
            return;
        }

        bool transcriptDirty = false;
        var commitBuffer = new List<WordToken>();

        foreach (var ev in events)
        {
            switch (ev)
            {
                case LanguageChangedEvent langEv:
                    _currentLanguage = langEv.LanguageCode;
                    _isRightToLeftHint = TextFormatter.IsRightToLeftLanguage(langEv.LanguageCode);
                    transcriptDirty = true;
                    break;

                case CommitEvent commitEv:
                    commitBuffer.AddRange(commitEv.Words);
                    var seg = TextFormatter.JoinWords(commitEv.Words);
                    if (!string.IsNullOrEmpty(seg))
                    {
                        _sessionCommitted = TextFormatter.AppendSegment(_sessionCommitted, seg);
                        transcriptDirty = true;
                    }
                    break;

                case ReplaceEvent replaceEv:
                    var fullText = TextFormatter.JoinWords(replaceEv.Words);
                    if (!string.IsNullOrEmpty(fullText))
                    {
                        runState.LastReplaceText = fullText;
                        _sessionCommitted = fullText;
                        transcriptDirty = true;
                    }
                    break;

                case PartialEvent partialEv:
                    var combined = partialEv.Open.Concat(partialEv.Tail);
                    _sessionPartial = TextFormatter.JoinWords(combined);
                    transcriptDirty = true;
                    break;
            }
        }

        if (transcriptDirty)
        {
            TranscriptChanged?.Invoke(this, EventArgs.Empty);
        }

        if (commitBuffer.Count > 0
            && _settings.InsertTiming == DictationInsertTiming.OnSentenceCommit
            && _settings.InjectionMode != TextInjectionMode.ClipboardOnly
            && !_cancelRequested)
        {
            var chunkText = TextFormatter.JoinWords(commitBuffer);
            if (!string.IsNullOrWhiteSpace(chunkText))
            {
                var formatted = TextFormatter.FormatForInjection(
                    chunkText,
                    addTrailingSpace: _settings.AddTrailingSpace && !isFinalFinish,
                    hasPriorText: runState.HasInsertedAnyText);

                if (runState.HasInsertedAnyText
                    && !string.IsNullOrEmpty(_lastInjectedText)
                    && !_lastInjectedText.EndsWith(' ')
                    && !_lastInjectedText.EndsWith('\n')
                    && formatted.Length > 0
                    && !formatted.StartsWith('\n')
                    && formatted[0] is not ('.' or ',' or '!' or '?' or ';' or ':'))
                {
                    formatted = " " + formatted;
                }

                await InjectChunkAsync(formatted, isFinalFinish, ct).ConfigureAwait(false);
                _lastInjectedText = formatted;
                runState.HasInsertedAnyText = true;
                _injectedAnyInSession = true;
            }
        }
        else if (isFinalFinish && _injectedAnyInSession && _settings.AddTrailingSpace)
        {
            // Keep clean spacing when user restarts dictation right away.
        }
    }

    private async Task InjectChunkAsync(string text, bool isFinalFlush, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            if (_settings.InjectionMode == TextInjectionMode.ClipboardOnly)
            {
                if (isFinalFlush)
                {
                    _textInjector.CopyToClipboard(text);
                    TextInjected?.Invoke(this, new InjectionResult(true, "Clipboard"));
                }
                return;
            }

            var ownHandle = OwnWindowHandleProvider?.Invoke() ?? nint.Zero;
            if (ownHandle != nint.Zero && _targetWindowHandle == ownHandle)
            {
                // Dictating while TinyVoice itself is focused: keep text in scratchpad safely.
                TextInjected?.Invoke(this, new InjectionResult(true, "Scratchpad"));
                return;
            }

            var result = await _textInjector.InjectTextAsync(
                text,
                _settings.InjectionMode,
                _settings.NewlineBehavior,
                _settings.RestoreClipboardAfterPaste,
                _targetWindowHandle,
                ct).ConfigureAwait(false);

            if (!result.Success)
            {
                LastError = result.ErrorMessage ?? "Text injection failed.";
            }

            TextInjected?.Invoke(this, result);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            TextInjected?.Invoke(this, new InjectionResult(false, "InjectionError", ex.Message));
        }
    }

    private IReadOnlyList<string>? ResolveAllowedLanguages()
    {
        var loaded = _engine.LoadedModel;
        if (loaded is null || loaded.Languages.Count == 0)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(_settings.ActiveLanguageCode)
            || _settings.ActiveLanguageCode.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return loaded.Languages;
        }

        var match = loaded.Languages.FirstOrDefault(l =>
            l.Equals(_settings.ActiveLanguageCode, StringComparison.OrdinalIgnoreCase));
        return match is not null ? [match] : loaded.Languages;
    }

    private void OnAudioChunkAvailable(object? sender, float[] chunk)
    {
        _audioChannel?.Writer.TryWrite(chunk);
    }

    private void OnAudioInputLevelChanged(object? sender, float level)
    {
        InputLevel = level;
        InputLevelChanged?.Invoke(this, level);
    }

    private void OnAudioCaptureError(object? sender, string message)
    {
        LastError = message;
        SetState(DictationState.Error, $"Microphone error: {message}");
    }

    private void SafeStopAudio()
    {
        try
        {
            _audioCapture.Stop();
        }
        catch
        {
            // Ignore stop exceptions
        }
    }

    private static float[] FlattenChunks(List<float[]> chunks, int totalLength)
    {
        var result = new float[totalLength];
        var offset = 0;
        foreach (var c in chunks)
        {
            c.AsSpan().CopyTo(result.AsSpan(offset));
            offset += c.Length;
        }
        return result;
    }

    private void SetState(DictationState state, string status)
    {
        State = state;
        StatusMessage = status;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearScratchpad()
    {
        _sessionCommitted = string.Empty;
        _sessionPartial = string.Empty;
        TranscriptChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _audioCapture.AudioChunkAvailable -= OnAudioChunkAvailable;
        _audioCapture.InputLevelChanged -= OnAudioInputLevelChanged;
        _audioCapture.CaptureError -= OnAudioCaptureError;

        _sessionCts?.Cancel();
        _audioChannel?.Writer.TryComplete();
        SafeStopAudio();

        try { _workerTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _sessionCts?.Dispose();
        _lifecycleLock.Dispose();
    }
}
