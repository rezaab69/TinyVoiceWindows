using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;

namespace TinyVoice.Core.Services;

/// <summary>
/// Manages local TinyASR model files and downloads/decompresses/verifies packs from Hugging Face.
/// </summary>
public sealed class ModelRepository : IModelRepository, IDisposable
{
    private const string IndexFileName = "installed_models.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly object _lock = new();
    private List<ModelCatalogEntry> _catalog;
    private Dictionary<string, InstalledModelInfo> _installed = new(StringComparer.OrdinalIgnoreCase);

    public string ModelsDirectory { get; private set; }
    public event EventHandler? CatalogChanged;

    public ModelRepository(string? modelsDirectory = null, HttpClient? httpClient = null)
    {
        ModelsDirectory = string.IsNullOrWhiteSpace(modelsDirectory)
            ? AppPaths.DefaultModelsDirectory
            : modelsDirectory;

        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd($"TinyVoice/{AppVersionInfo.Current} (+https://huggingface.co/TelegramMessenger/TinyASR)");
            _ownsHttp = true;
        }

        _catalog = [.. LanguageCatalog.GetBuiltInCatalog()];
        ReloadInstalled();
    }

    public void SetModelsDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = AppPaths.DefaultModelsDirectory;
        }

        lock (_lock)
        {
            ModelsDirectory = directory;
            ReloadInstalled();
        }
        CatalogChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<ModelCatalogEntry> GetCatalog()
    {
        lock (_lock)
        {
            return [.. _catalog];
        }
    }

    public IReadOnlyDictionary<string, InstalledModelInfo> GetInstalledModels()
    {
        lock (_lock)
        {
            return new Dictionary<string, InstalledModelInfo>(_installed, StringComparer.OrdinalIgnoreCase);
        }
    }

    public InstalledModelInfo? GetInstalled(string modelId)
    {
        lock (_lock)
        {
            if (_installed.TryGetValue(modelId, out var info) && File.Exists(info.LocalPath))
            {
                return info;
            }
            return null;
        }
    }

    public bool IsInstalled(string modelId) => GetInstalled(modelId) is not null;

    public async Task<IReadOnlyList<ModelCatalogEntry>> RefreshCatalogFromRemoteAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(LanguageCatalog.HuggingFaceTreeApiUrl, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

        var merged = LanguageCatalog.GetBuiltInCatalog().ToDictionary(m => m.FileName, StringComparer.OrdinalIgnoreCase);
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("path", out var pathProp))
            {
                continue;
            }

            var path = pathProp.GetString();
            if (string.IsNullOrEmpty(path) || !path.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = path["models/".Length..];
            var size = item.TryGetProperty("size", out var sizeProp) && sizeProp.TryGetInt64(out var parsedSize)
                ? parsedSize
                : 0L;

            if (merged.TryGetValue(fileName, out var existing))
            {
                if (size > 0 && size != existing.DownloadSizeBytes)
                {
                    merged[fileName] = existing with { DownloadSizeBytes = size };
                }
            }
            else if (fileName.EndsWith(".tzf.gz", StringComparison.OrdinalIgnoreCase))
            {
                merged[fileName] = LanguageCatalog.CreateDynamicEntry(fileName, size);
            }
        }

        // Keep curated ordering for built-in entries, append new dynamic entries sorted alphabetically
        var ordered = new List<ModelCatalogEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in LanguageCatalog.GetBuiltInCatalog())
        {
            ordered.Add(merged[builtIn.FileName]);
            seen.Add(builtIn.FileName);
        }

        foreach (var extra in merged.Values.Where(v => !seen.Contains(v.FileName)).OrderBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            ordered.Add(extra);
        }

        lock (_lock)
        {
            _catalog = ordered;
        }

        CatalogChanged?.Invoke(this, EventArgs.Empty);
        return ordered;
    }

    public async Task<InstalledModelInfo> DownloadAndInstallAsync(
        ModelCatalogEntry entry,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(ModelsDirectory);

        var gzTempPath = Path.Combine(ModelsDirectory, $"{entry.FileName}.{Guid.NewGuid():N}.downloading");
        var rawTempPath = Path.Combine(ModelsDirectory, $"{entry.LocalFileName}.{Guid.NewGuid():N}.tmp");
        var finalPath = Path.Combine(ModelsDirectory, entry.LocalFileName);

        try
        {
            progress?.Report(new ModelDownloadProgress(entry.Id, "Connecting…", 0, entry.DownloadSizeBytes, 0));

            using var request = new HttpRequestMessage(HttpMethod.Get, entry.DownloadUrl);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? (entry.DownloadSizeBytes > 0 ? entry.DownloadSizeBytes : null);
            var stopwatch = Stopwatch.StartNew();
            long received = 0;
            long lastReportMs = 0;
            string gzSha256;

            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var fileStream = new FileStream(gzTempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    sha.AppendData(buffer, 0, read);
                    received += read;

                    var elapsedMs = stopwatch.ElapsedMilliseconds;
                    if (elapsedMs - lastReportMs >= 80 || received == totalBytes)
                    {
                        lastReportMs = elapsedMs;
                        var bps = elapsedMs > 0 ? received / (elapsedMs / 1000.0) : 0;
                        progress?.Report(new ModelDownloadProgress(entry.Id, "Downloading…", received, totalBytes, bps));
                    }
                }

                gzSha256 = Convert.ToHexStringLower(sha.GetHashAndReset());
            }

            if (!string.IsNullOrWhiteSpace(entry.ExpectedCompressedSha256)
                && !gzSha256.Equals(entry.ExpectedCompressedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"SHA-256 checksum mismatch for {entry.FileName}. Please retry the download.");
            }

            progress?.Report(new ModelDownloadProgress(entry.Id, "Extracting…", totalBytes ?? received, totalBytes ?? received, 0));

            var rawSha256 = await DecompressGzipWithHashAsync(gzTempPath, rawTempPath, cancellationToken).ConfigureAwait(false);
            var finalInfo = new FileInfo(rawTempPath);
            if (finalInfo.Length < 1024)
            {
                throw new InvalidDataException($"Extracted model file {entry.LocalFileName} is unexpectedly small ({finalInfo.Length} bytes).");
            }

            // Atomic move into destination
            File.Move(rawTempPath, finalPath, overwrite: true);

            var installed = new InstalledModelInfo
            {
                Id = entry.Id,
                LocalPath = finalPath,
                FileSizeBytes = new FileInfo(finalPath).Length,
                InstalledAtUtc = DateTimeOffset.UtcNow,
                CompressedSha256 = gzSha256,
                UncompressedSha256 = rawSha256
            };

            lock (_lock)
            {
                _installed[entry.Id] = installed;
                SaveIndexUnsafe();
            }

            progress?.Report(new ModelDownloadProgress(entry.Id, "Installed", totalBytes ?? received, totalBytes ?? received, 0));
            CatalogChanged?.Invoke(this, EventArgs.Empty);
            return installed;
        }
        finally
        {
            TryDeleteFile(gzTempPath);
            TryDeleteFile(rawTempPath);
        }
    }

    public async Task<bool> VerifyInstalledAsync(string modelId, CancellationToken cancellationToken = default)
    {
        var installed = GetInstalled(modelId);
        if (installed is null || !File.Exists(installed.LocalPath))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(installed.UncompressedSha256))
        {
            return new FileInfo(installed.LocalPath).Length >= 1024;
        }

        await using var stream = new FileStream(installed.LocalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hashBytes = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        var actual = Convert.ToHexStringLower(hashBytes);
        return actual.Equals(installed.UncompressedSha256, StringComparison.OrdinalIgnoreCase);
    }

    public bool DeleteInstalled(string modelId)
    {
        bool deleted = false;
        lock (_lock)
        {
            if (_installed.Remove(modelId, out var info))
            {
                deleted = TryDeleteFile(info.LocalPath);
                SaveIndexUnsafe();
            }
            else
            {
                var entry = _catalog.FirstOrDefault(e => e.Id.Equals(modelId, StringComparison.OrdinalIgnoreCase));
                if (entry is not null)
                {
                    var path = Path.Combine(ModelsDirectory, entry.LocalFileName);
                    deleted = TryDeleteFile(path);
                }
            }
        }

        if (deleted)
        {
            CatalogChanged?.Invoke(this, EventArgs.Empty);
        }
        return deleted;
    }

    public static async Task<string> DecompressGzipWithHashAsync(string sourceGzPath, string destinationPath, CancellationToken cancellationToken = default)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var input = new FileStream(sourceGzPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using var gzip = new GZipStream(input, CompressionMode.Decompress);
        await using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        int read;
        while ((read = await gzip.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            sha.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private void ReloadInstalled()
    {
        _installed = new Dictionary<string, InstalledModelInfo>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(ModelsDirectory))
        {
            return;
        }

        var indexPath = Path.Combine(ModelsDirectory, IndexFileName);
        if (File.Exists(indexPath))
        {
            try
            {
                var json = File.ReadAllText(indexPath);
                var items = JsonSerializer.Deserialize<List<InstalledModelInfo>>(json, JsonOptions);
                if (items is not null)
                {
                    foreach (var item in items)
                    {
                        if (File.Exists(item.LocalPath))
                        {
                            _installed[item.Id] = item;
                        }
                    }
                }
            }
            catch
            {
                // Rebuild from directory scan below.
            }
        }

        // Also discover models placed manually into ModelsDirectory.
        foreach (var entry in _catalog)
        {
            if (_installed.ContainsKey(entry.Id))
            {
                continue;
            }

            var path = Path.Combine(ModelsDirectory, entry.LocalFileName);
            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                if (fi.Length >= 1024)
                {
                    _installed[entry.Id] = new InstalledModelInfo
                    {
                        Id = entry.Id,
                        LocalPath = path,
                        FileSizeBytes = fi.Length,
                        InstalledAtUtc = fi.LastWriteTimeUtc
                    };
                }
            }
        }
    }

    private void SaveIndexUnsafe()
    {
        Directory.CreateDirectory(ModelsDirectory);
        var indexPath = Path.Combine(ModelsDirectory, IndexFileName);
        var tempPath = indexPath + ".tmp";
        var json = JsonSerializer.Serialize(_installed.Values.OrderBy(v => v.Id).ToList(), JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, indexPath, overwrite: true);
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch
        {
            // Best-effort cleanup
        }
        return false;
    }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
