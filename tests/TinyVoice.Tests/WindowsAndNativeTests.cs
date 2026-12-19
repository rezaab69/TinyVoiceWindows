using System.Runtime.InteropServices;
using TinyVoice.Core.Models;
using TinyVoice.Engine.TinyAsr;
using TinyVoice.Windows;
using Xunit;

namespace TinyVoice.Tests;

public sealed class WindowsAndNativeTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Space", true, true, false, 0x20, "Ctrl+Alt+Space")]
    [InlineData("Ctrl+Shift+V", true, false, true, 0x56, "Ctrl+Shift+V")]
    [InlineData("RightAlt", false, false, false, 0xA5, "RightAlt")]
    [InlineData("RightCtrl", false, false, false, 0xA3, "RightCtrl")]
    [InlineData("F9", false, false, false, 0x78, "F9")]
    public void HotkeyGesture_ParsesValidShortcuts(
        string input, bool ctrl, bool alt, bool shift, ushort expectedVk, string formatted)
    {
        Assert.True(HotkeyGesture.TryParse(input, out var gesture, out var err), err);
        Assert.NotNull(gesture);
        Assert.Equal(ctrl, gesture!.Ctrl);
        Assert.Equal(alt, gesture.Alt);
        Assert.Equal(shift, gesture.Shift);
        Assert.Equal(expectedVk, gesture.VirtualKey);
        Assert.Equal(formatted, gesture.DisplayText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+BogusKey")]
    public void HotkeyGesture_RejectsInvalidShortcuts(string input)
    {
        Assert.False(HotkeyGesture.TryParse(input, out _, out var err));
        Assert.False(string.IsNullOrWhiteSpace(err));
    }

    [Fact]
    public void Win32InputStruct_MatchesWindowsAbiSize()
    {
        var type = typeof(HotkeyGesture).Assembly.GetType("TinyVoice.Windows.NativeMethods+INPUT");
        Assert.NotNull(type);
        var expected = Environment.Is64BitProcess ? 40 : 28;
        Assert.Equal(expected, Marshal.SizeOf(type!));
    }

    [Fact]
    public async Task TinyAsrEngine_LoadsNativeDllAndRejectsInvalidBytesSafely()
    {
        using var engine = new TinyAsrSpeechEngine();
        Assert.True(engine.IsNativeLibraryAvailable, "Expected tinyasr.dll to be copied beside test binaries.");
        Assert.True(engine.ApiVersion >= 8, $"Unexpected TinyASR API version: {engine.ApiVersion}");

        var tempDir = Path.Combine(Path.GetTempPath(), "TinyVoiceNative_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var fakeModel = Path.Combine(tempDir, "bad.tzf");
            var fakeVad = Path.Combine(tempDir, "bad.onnx");
            await File.WriteAllBytesAsync(fakeModel, [1, 2, 3, 4]);
            await File.WriteAllBytesAsync(fakeVad, [5, 6, 7, 8]);

            var dummy = LanguageCatalog.GetBuiltInCatalog().First(e => e.Kind == ModelArtifactKind.SpeechModel);
            var ex = await Assert.ThrowsAsync<InvalidDataException>(
                () => engine.LoadModelAsync(dummy, fakeModel, fakeVad, null, 1));
            Assert.Contains("TinyASR failed to load", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
