using TinyVoice.Core.Models;

namespace TinyVoice.Core.Abstractions;

/// <summary>
/// Optional spoken language identifier (implemented via TinyLID).
/// </summary>
public interface ILanguageDetector : IDisposable
{
    bool IsLoaded { get; }
    Task LoadAsync(string modelPath, string? vadPath, int threads, CancellationToken cancellationToken = default);
    void Unload();

    /// <summary>
    /// Detects the most likely language code restricted to <paramref name="allowedLanguages"/>.
    /// Returns null if the detector is unavailable or confidence is insufficient.
    /// </summary>
    string? DetectLanguage(ReadOnlySpan<float> pcm16kMono, IReadOnlyList<string> allowedLanguages);
}

/// <summary>
/// Manages the local model cache, catalog metadata, and downloads from Hugging Face.
/// </summary>
public interface IModelRepository
{
    string ModelsDirectory { get; }
    event EventHandler? CatalogChanged;

    void SetModelsDirectory(string directory);
    IReadOnlyList<ModelCatalogEntry> GetCatalog();
    IReadOnlyDictionary<string, InstalledModelInfo> GetInstalledModels();
    InstalledModelInfo? GetInstalled(string modelId);
    bool IsInstalled(string modelId);

    Task<IReadOnlyList<ModelCatalogEntry>> RefreshCatalogFromRemoteAsync(CancellationToken cancellationToken = default);

    Task<InstalledModelInfo> DownloadAndInstallAsync(
        ModelCatalogEntry entry,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<bool> VerifyInstalledAsync(string modelId, CancellationToken cancellationToken = default);
    bool DeleteInstalled(string modelId);
}

/// <summary>
/// Captures 16 kHz mono float32 audio chunks in [-1, 1] from the selected microphone.
/// </summary>
public interface IAudioCaptureService : IDisposable
{
    bool IsCapturing { get; }
    event EventHandler<float[]>? AudioChunkAvailable;
    event EventHandler<float>? InputLevelChanged;
    event EventHandler<string>? CaptureError;

    IReadOnlyList<AudioDeviceInfo> GetInputDevices();
    void Start(string? deviceId, float gain = 1.0f);
    void Stop();
}

/// <summary>
/// Injects recognized text into whichever Windows application currently has focus.
/// </summary>
public interface ITextInjector
{
    nint GetForegroundWindowHandle();
    string? GetWindowTitle(nint windowHandle);
    Task<InjectionResult> InjectTextAsync(
        string text,
        TextInjectionMode mode,
        NewlineBehavior newlineBehavior,
        bool restoreClipboard,
        nint preferredTargetWindow = 0,
        CancellationToken cancellationToken = default);
    void CopyToClipboard(string text);
}

/// <summary>
/// Registers a system-wide dictation shortcut (toggle or hold/push-to-talk).
/// </summary>
public interface IGlobalHotkeyService : IDisposable
{
    bool IsRegistered { get; }
    string? LastError { get; }
    event EventHandler? HotkeyPressed;
    event EventHandler? HotkeyReleased;
    event EventHandler? EscapePressed;

    bool Register(string gesture, HotkeyMode mode, bool captureEscape);
    void Unregister();
}

/// <summary>
/// Persistent settings store.
/// </summary>
public interface ISettingsStore
{
    string SettingsPath { get; }
    AppSettings Load();
    void Save(AppSettings settings);
}

/// <summary>
/// Persistent local dictation history store.
/// </summary>
public interface IHistoryStore
{
    IReadOnlyList<DictationHistoryEntry> Load();
    void Append(DictationHistoryEntry entry, int maxEntries);
    void Delete(string id);
    void Clear();
}

/// <summary>
/// Optional Windows startup registration adapter.
/// </summary>
public interface IStartupService
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
}

/// <summary>
/// Optional audio feedback cue player.
/// </summary>
public interface ISoundCueService
{
    void PlayStart();
    void PlayStop();
    void PlayError();
}
