namespace TinyVoice.Core.Models;

/// <summary>
/// Kind of TinyASR downloadable artifact.
/// </summary>
public enum ModelArtifactKind
{
    SpeechModel,
    VoiceActivityDetector,
    ParagraphSegmenter,
    LanguageIdentifier
}

/// <summary>
/// Metadata describing a downloadable model pack from TelegramMessenger/TinyASR.
/// </summary>
public sealed record ModelCatalogEntry
{
    public required string Id { get; init; }
    public required string FileName { get; init; }
    public required string DisplayName { get; init; }
    public required string Description { get; init; }
    public required ModelArtifactKind Kind { get; init; }
    public required string[] Languages { get; init; }
    public required string[] LanguageNames { get; init; }
    public required string Architecture { get; init; }
    public required long DownloadSizeBytes { get; init; }
    public required string DownloadUrl { get; init; }
    public string? ExpectedCompressedSha256 { get; init; }
    public bool IsRequired { get; init; }
    public bool ContainsRightToLeft { get; init; }
    public bool IsMultilingual => Languages.Length > 1;
    public string LocalFileName => FileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
        ? FileName[..^3]
        : FileName;
    public string DownloadSizeLabel => $"{DownloadSizeBytes / (1024.0 * 1024.0):F1} MB";
    public string ArchitectureBadge => Architecture switch
    {
        "zapformer" => "Zapformer INT4",
        "zipformer" => "Zipformer INT4",
        "onnx" => "Silero ONNX",
        "tinypar" => "TinyPar INT4",
        "tinylid" => "TinyLID INT4",
        _ => Architecture
    };
}

/// <summary>
/// Tracks local installation state of a catalog model.
/// </summary>
public sealed class InstalledModelInfo
{
    public required string Id { get; init; }
    public required string LocalPath { get; init; }
    public required long FileSizeBytes { get; init; }
    public required DateTimeOffset InstalledAtUtc { get; init; }
    public string? CompressedSha256 { get; init; }
    public string? UncompressedSha256 { get; init; }
}

/// <summary>
/// Live progress update reported while downloading and installing a model pack.
/// </summary>
public sealed record ModelDownloadProgress(
    string ModelId,
    string Stage,
    long BytesReceived,
    long? TotalBytes,
    double BytesPerSecond)
{
    public double Fraction => TotalBytes is > 0
        ? Math.Clamp(BytesReceived / (double)TotalBytes.Value, 0.0, 1.0)
        : 0.0;
    public int Percent => (int)Math.Round(Fraction * 100.0);
}
