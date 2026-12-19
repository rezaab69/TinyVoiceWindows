using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;
using Xunit;

namespace TinyVoice.Tests;

public sealed class LanguageCatalogAndRepositoryTests
{
    [Fact]
    public void BuiltInCatalog_HasAllOfficialPacksWithUniqueIdsAndHttpsUrls()
    {
        var catalog = LanguageCatalog.GetBuiltInCatalog();
        Assert.Equal(41, catalog.Count); // 38 speech packs + silero_vad + tinypar + tinylid
        Assert.Equal(38, catalog.Count(e => e.Kind == ModelArtifactKind.SpeechModel));
        Assert.Equal(catalog.Count, catalog.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(catalog, e => Assert.StartsWith("https://huggingface.co/TelegramMessenger/TinyASR/", e.DownloadUrl));
        Assert.Contains(catalog, e => e.Id == LanguageCatalog.VadModelId && e.IsRequired);
        Assert.Contains(catalog, e => e.Id == "en-fa" && e.ContainsRightToLeft);
        Assert.Contains(catalog, e => e.Id == "en-ru-uk" && e.IsMultilingual);
    }

    [Fact]
    public async Task DecompressGzipWithHashAsync_DecompressesAndComputesExactSha256()
    {
        var dir = Path.Combine(Path.GetTempPath(), "TinyVoiceTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var payload = Encoding.UTF8.GetBytes(new string('A', 4096) + "TinyASR test payload");
            var expectedSha = Convert.ToHexStringLower(SHA256.HashData(payload));

            var gzPath = Path.Combine(dir, "sample.tzf.gz");
            var outPath = Path.Combine(dir, "sample.tzf");
            await using (var fs = File.Create(gzPath))
            await using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            {
                await gz.WriteAsync(payload);
            }

            var actualSha = await ModelRepository.DecompressGzipWithHashAsync(gzPath, outPath);
            Assert.Equal(expectedSha, actualSha);
            Assert.Equal(payload, await File.ReadAllBytesAsync(outPath));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SettingsStore_RoundTripsAndHandlesCorruptJson()
    {
        var dir = Path.Combine(Path.GetTempPath(), "TinyVoiceSettings_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var store = new SettingsStore(path);

            var original = new AppSettings
            {
                Hotkey = "RightAlt",
                HotkeyMode = HotkeyMode.PushToTalk,
                InjectionMode = TextInjectionMode.ClipboardPaste,
                ActiveModelId = "en-es-it-pt",
                BeamWidth = 2,
                ThemeMode = AppThemeMode.Light
            };
            store.Save(original);

            var loaded = store.Load();
            Assert.Equal("RightAlt", loaded.Hotkey);
            Assert.Equal(HotkeyMode.PushToTalk, loaded.HotkeyMode);
            Assert.Equal(TextInjectionMode.ClipboardPaste, loaded.InjectionMode);
            Assert.Equal("en-es-it-pt", loaded.ActiveModelId);
            Assert.Equal(2, loaded.BeamWidth);
            Assert.Equal(AppThemeMode.Light, loaded.ThemeMode);

            // Corrupt JSON falls back cleanly to defaults
            File.WriteAllText(path, "{ broken json");
            var fallback = store.Load();
            Assert.Equal("Ctrl+Alt+Space", fallback.Hotkey);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AppVersionInfo_ReturnsCleanVersionString()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppVersionInfo.Current));
        Assert.DoesNotContain('+', AppVersionInfo.Current);
        Assert.Equal($"v{AppVersionInfo.Current}", AppVersionInfo.Display);
        Assert.True(Version.TryParse(AppVersionInfo.Current, out _));
    }
}
