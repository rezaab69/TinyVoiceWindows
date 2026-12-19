using TinyVoice.Core.Models;

namespace TinyVoice.Core.Abstractions;

/// <summary>
/// Represents an active streaming speech recognition session.
/// Implementations are not guaranteed to be thread-safe; callers should serialize calls.
/// </summary>
public interface ISpeechSession : IDisposable
{
    string CurrentLanguage { get; }
    IReadOnlyList<SpeechSessionEvent> Push(ReadOnlySpan<float> pcm16kMono);
    IReadOnlyList<SpeechSessionEvent> Finish();
}

/// <summary>
/// Abstraction over an offline speech recognition engine so additional backends can be plugged in.
/// </summary>
public interface ISpeechEngine : IDisposable
{
    string EngineName { get; }
    uint ApiVersion { get; }
    bool IsNativeLibraryAvailable { get; }
    LoadedModelInfo? LoadedModel { get; }

    Task<LoadedModelInfo> LoadModelAsync(
        ModelCatalogEntry model,
        string modelFilePath,
        string vadFilePath,
        string? paragraphModelPath,
        int threads,
        CancellationToken cancellationToken = default);

    void Unload();

    /// <summary>
    /// Creates a new live streaming session against the currently loaded model.
    /// </summary>
    ISpeechSession CreateSession(
        IReadOnlyList<string>? allowedLanguages,
        string? startLanguage,
        int beamWidth,
        bool lowCpu);

    /// <summary>
    /// Transcribes a complete 16 kHz mono float32 audio buffer using full-context decoding.
    /// </summary>
    Task<IReadOnlyList<WordToken>> TranscribeAudioAsync(
        float[] pcm16kMono,
        IReadOnlyList<string>? allowedLanguages,
        int beamWidth,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
