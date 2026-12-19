using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;
using Xunit;

namespace TinyVoice.Tests;

public sealed class DictationCoordinatorTests
{
    [Fact]
    public async Task ToggleDictation_InjectsIntoExternalWindowAndSavesHistory()
    {
        var tempDir = CreateTempDir();
        try
        {
            var fakeEngine = new FakeSpeechEngine();
            var fakeAudio = new FakeAudioCaptureService();
            var fakeInjector = new FakeTextInjector(foregroundHandle: 0x2000, windowTitle: "Notepad");
            var settingsStore = new SettingsStore(Path.Combine(tempDir, "settings.json"));
            var historyStore = new HistoryStore(Path.Combine(tempDir, "history.json"));

            using var repo = new ModelRepository(Path.Combine(tempDir, "models"));
            using var coordinator = new DictationCoordinator(
                fakeEngine,
                new FakeLanguageDetector(),
                repo,
                fakeAudio,
                fakeInjector,
                settingsStore,
                historyStore,
                new NoOpSoundCueService())
            {
                OwnWindowHandleProvider = () => 0x1000
            };

            await coordinator.StartDictationAsync();
            Assert.Equal(DictationState.Listening, coordinator.State);

            fakeAudio.EmitChunk(new float[1600]);
            await WaitUntilAsync(() => fakeInjector.InjectedChunks.Count > 0, TimeSpan.FromSeconds(2));
            await coordinator.StopDictationAsync();

            Assert.Equal(DictationState.Idle, coordinator.State);
            Assert.Null(coordinator.LastError);
            Assert.Single(fakeInjector.InjectedChunks);
            Assert.Equal("سلام دنیا ", fakeInjector.InjectedChunks[0]);
            Assert.Equal((nint)0x2000, fakeInjector.LastTargetWindow);

            var history = historyStore.Load();
            Assert.Single(history);
            Assert.Equal("سلام دنیا", history[0].Text);
            Assert.Equal("Notepad", history[0].TargetAppTitle);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ToggleDictation_SkipsInjectionForOwnWindowAndSavesHistory()
    {
        var tempDir = CreateTempDir();
        try
        {
            var fakeInjector = new FakeTextInjector(foregroundHandle: 0x1000, windowTitle: "TinyVoice");
            var fakeAudio = new FakeAudioCaptureService();
            var historyStore = new HistoryStore(Path.Combine(tempDir, "history.json"));
            InjectionResult? lastResult = null;

            using var repo = new ModelRepository(Path.Combine(tempDir, "models"));
            using var coordinator = new DictationCoordinator(
                new FakeSpeechEngine(),
                new FakeLanguageDetector(),
                repo,
                fakeAudio,
                fakeInjector,
                new SettingsStore(Path.Combine(tempDir, "settings.json")),
                historyStore,
                new NoOpSoundCueService())
            {
                OwnWindowHandleProvider = () => 0x1000
            };
            coordinator.TextInjected += (_, r) => lastResult = r;

            await coordinator.StartDictationAsync();
            fakeAudio.EmitChunk(new float[1600]);
            await WaitUntilAsync(() => lastResult is not null, TimeSpan.FromSeconds(2));
            await coordinator.StopDictationAsync();

            Assert.Empty(fakeInjector.InjectedChunks);
            Assert.Equal("Scratchpad", lastResult?.MethodUsed);
            Assert.Single(historyStore.Load());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task InjectError_SurfacesErrorWithoutSkippingHistory()
    {
        var tempDir = CreateTempDir();
        try
        {
            var fakeInjector = new FakeTextInjector(foregroundHandle: 0x3000, windowTitle: "Admin Terminal")
            {
                ExceptionToThrow = new InvalidOperationException("Simulated injection failure")
            };
            var fakeAudio = new FakeAudioCaptureService();
            var historyStore = new HistoryStore(Path.Combine(tempDir, "history.json"));
            InjectionResult? lastResult = null;

            using var repo = new ModelRepository(Path.Combine(tempDir, "models"));
            using var coordinator = new DictationCoordinator(
                new FakeSpeechEngine(),
                new FakeLanguageDetector(),
                repo,
                fakeAudio,
                fakeInjector,
                new SettingsStore(Path.Combine(tempDir, "settings.json")),
                historyStore,
                new NoOpSoundCueService())
            {
                OwnWindowHandleProvider = () => 0x1000
            };
            coordinator.TextInjected += (_, r) => lastResult = r;

            await coordinator.StartDictationAsync();
            fakeAudio.EmitChunk(new float[1600]);
            await WaitUntilAsync(() => lastResult is not null, TimeSpan.FromSeconds(2));
            await coordinator.StopDictationAsync();

            Assert.Equal(DictationState.Error, coordinator.State);
            Assert.Contains("Simulated injection failure", coordinator.LastError);
            Assert.False(lastResult?.Success);
            Assert.Single(historyStore.Load());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "TinyVoiceCoord_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }
    }

    private sealed class FakeSpeechEngine : ISpeechEngine
    {
        public string EngineName => "Fake";
        public uint ApiVersion => 9;
        public bool IsNativeLibraryAvailable => true;
        public LoadedModelInfo? LoadedModel { get; } = new("fa", "Persian", ["fa"], 320, false, false, 9);

        public Task<LoadedModelInfo> LoadModelAsync(ModelCatalogEntry model, string modelFilePath, string vadFilePath, string? paragraphModelPath, int threads, CancellationToken cancellationToken = default)
            => Task.FromResult(LoadedModel!);

        public void Unload() { }
        public ISpeechSession CreateSession(IReadOnlyList<string>? allowedLanguages, string? startLanguage, int beamWidth, bool lowCpu) => new FakeSpeechSession();
        public Task<IReadOnlyList<WordToken>> TranscribeAudioAsync(float[] pcm16kMono, IReadOnlyList<string>? allowedLanguages, int beamWidth, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WordToken>>([]);
        public void Dispose() { }
    }

    private sealed class FakeSpeechSession : ISpeechSession
    {
        private bool _emitted;
        public string CurrentLanguage => "fa";

        public IReadOnlyList<SpeechSessionEvent> Push(ReadOnlySpan<float> pcm16kMono)
        {
            if (_emitted) return [];
            _emitted = true;
            return [new CommitEvent([new WordToken("سلام", 0.0, 0.3), new WordToken("دنیا", 0.35, 0.7)])];
        }

        public IReadOnlyList<SpeechSessionEvent> Finish() => [];
        public void Dispose() { }
    }

    private sealed class FakeLanguageDetector : ILanguageDetector
    {
        public bool IsLoaded => false;
        public Task LoadAsync(string modelPath, string? vadPath, int threads, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Unload() { }
        public string? DetectLanguage(ReadOnlySpan<float> pcm16kMono, IReadOnlyList<string> allowedLanguages) => null;
        public void Dispose() { }
    }

    private sealed class FakeAudioCaptureService : IAudioCaptureService
    {
        public bool IsCapturing { get; private set; }
        public event EventHandler<float[]>? AudioChunkAvailable;
        public event EventHandler<float>? InputLevelChanged;
        public event EventHandler<string>? CaptureError;

        public IReadOnlyList<AudioDeviceInfo> GetInputDevices() => [new AudioDeviceInfo("0", "Fake Mic", true)];
        public void Start(string? deviceId, float gain = 1.0f) => IsCapturing = true;
        public void Stop() => IsCapturing = false;
        public void EmitChunk(float[] chunk)
        {
            InputLevelChanged?.Invoke(this, 0.5f);
            AudioChunkAvailable?.Invoke(this, chunk);
            _ = CaptureError;
        }
        public void Dispose() { }
    }

    private sealed class FakeTextInjector(nint foregroundHandle, string windowTitle) : ITextInjector
    {
        public List<string> InjectedChunks { get; } = [];
        public nint LastTargetWindow { get; private set; }
        public Exception? ExceptionToThrow { get; set; }

        public nint GetForegroundWindowHandle() => foregroundHandle;
        public string? GetWindowTitle(nint windowHandle) => windowTitle;

        public Task<InjectionResult> InjectTextAsync(string text, TextInjectionMode mode, NewlineBehavior newlineBehavior, bool restoreClipboard, nint preferredTargetWindow = 0, CancellationToken cancellationToken = default)
        {
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }
            LastTargetWindow = preferredTargetWindow;
            InjectedChunks.Add(text);
            return Task.FromResult(new InjectionResult(true, "SendInput"));
        }

        public void CopyToClipboard(string text) { }
    }

    private sealed class NoOpSoundCueService : ISoundCueService
    {
        public void PlayStart() { }
        public void PlayStop() { }
        public void PlayError() { }
    }
}
