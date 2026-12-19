namespace TinyVoice.Core.Models;

/// <summary>
/// A single word token produced by TinyASR with start/end timestamps in seconds.
/// </summary>
public sealed record WordToken(string Text, double Start, double End, bool Join = false);

/// <summary>
/// Structured event emitted by a live speech recognition session.
/// </summary>
public abstract record SpeechSessionEvent;

/// <summary>
/// Finalized words appended to the session transcript.
/// </summary>
public sealed record CommitEvent(IReadOnlyList<WordToken> Words) : SpeechSessionEvent;

/// <summary>
/// Full-session paragraph-formatted replacement emitted at finish when TinyPar is enabled.
/// </summary>
public sealed record ReplaceEvent(IReadOnlyList<WordToken> Words) : SpeechSessionEvent;

/// <summary>
/// Non-final hypothesis replacing the previous partial preview.
/// </summary>
public sealed record PartialEvent(IReadOnlyList<WordToken> Open, IReadOnlyList<WordToken> Tail) : SpeechSessionEvent;

/// <summary>
/// Notification that a multilingual session switched its active language.
/// </summary>
public sealed record LanguageChangedEvent(string LanguageCode) : SpeechSessionEvent;

/// <summary>
/// End-of-turn probability estimate produced at a speech pause or finish.
/// </summary>
public sealed record EndOfTurnEvent(double AtSeconds, double Probability) : SpeechSessionEvent;

/// <summary>
/// High-level state of the voice typing state machine.
/// </summary>
public enum DictationState
{
    NoModel,
    LoadingModel,
    Idle,
    Listening,
    Finalizing,
    Error
}

/// <summary>
/// Result of injecting text into the active foreground application.
/// </summary>
public sealed record InjectionResult(bool Success, string MethodUsed, string? ErrorMessage = null);

/// <summary>
/// Saved dictation history item stored locally on the user's machine.
/// </summary>
public sealed record DictationHistoryEntry
{
    public required string Id { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string Text { get; init; }
    public required string ModelId { get; init; }
    public required string LanguageCode { get; init; }
    public required double DurationSeconds { get; init; }
    public string? TargetAppTitle { get; init; }
}

/// <summary>
/// Represents an audio capture device (microphone).
/// </summary>
public sealed record AudioDeviceInfo(string Id, string Name, bool IsDefault);

/// <summary>
/// Information about a loaded speech model instance.
/// </summary>
public sealed record LoadedModelInfo(
    string ModelId,
    string DisplayName,
    IReadOnlyList<string> Languages,
    uint ChunkMs,
    bool HasParagraphModel,
    bool HasLanguageDetector,
    uint EngineApiVersion);
