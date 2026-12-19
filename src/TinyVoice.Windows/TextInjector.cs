using System.Runtime.InteropServices;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;

namespace TinyVoice.Windows;

/// <summary>
/// Injects Unicode text into any active Windows application using SendInput
/// and/or clipboard paste (with safe clipboard restoration).
/// </summary>
public sealed class TextInjector : ITextInjector
{
    private const int HybridClipboardThreshold = 80;

    public nint GetForegroundWindowHandle() => NativeMethods.GetForegroundWindow();

    public string? GetWindowTitle(nint windowHandle)
    {
        if (windowHandle == nint.Zero) return null;
        var len = NativeMethods.GetWindowTextLength(windowHandle);
        if (len <= 0) return null;
        var buffer = new char[len + 1];
        var copied = NativeMethods.GetWindowText(windowHandle, buffer, buffer.Length);
        return copied > 0 ? new string(buffer, 0, copied) : null;
    }

    public async Task<InjectionResult> InjectTextAsync(
        string text,
        TextInjectionMode mode,
        NewlineBehavior newlineBehavior,
        bool restoreClipboard,
        nint preferredTargetWindow = 0,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new InjectionResult(true, "None");
        }

        var normalized = newlineBehavior == NewlineBehavior.Space
            ? text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ')
            : text.Replace("\r\n", "\n").Replace('\r', '\n');

        if (mode == TextInjectionMode.ClipboardOnly)
        {
            return TrySetClipboardText(normalized)
                ? new InjectionResult(true, "Clipboard")
                : new InjectionResult(false, "Clipboard", "Unable to open Windows clipboard.");
        }

        // Restore focus gently only if focus wandered unexpectedly before injection.
        var currentFg = NativeMethods.GetForegroundWindow();
        if (preferredTargetWindow != nint.Zero && currentFg != preferredTargetWindow)
        {
            NativeMethods.SetForegroundWindow(preferredTargetWindow);
            await Task.Delay(30, cancellationToken).ConfigureAwait(false);
        }

        var useClipboard = mode == TextInjectionMode.ClipboardPaste
                           || (mode == TextInjectionMode.Hybrid
                               && (normalized.Length >= HybridClipboardThreshold || normalized.Contains('\n')));

        if (useClipboard)
        {
            var pasteResult = await InjectViaClipboardAsync(normalized, restoreClipboard, cancellationToken).ConfigureAwait(false);
            if (pasteResult.Success || mode == TextInjectionMode.ClipboardPaste)
            {
                return pasteResult;
            }
            // Hybrid fallback to SendInput Unicode if clipboard is temporarily locked.
        }

        return await InjectViaUnicodeSendInputAsync(normalized, newlineBehavior, cancellationToken).ConfigureAwait(false);
    }

    public void CopyToClipboard(string text) => TrySetClipboardText(text);

    private static async Task<InjectionResult> InjectViaUnicodeSendInputAsync(
        string text,
        NewlineBehavior newlineBehavior,
        CancellationToken cancellationToken)
    {
        var inputSize = Marshal.SizeOf<NativeMethods.INPUT>();
        var batch = new List<NativeMethods.INPUT>(64);
        uint totalSent = 0;

        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                await FlushBatchAsync(batch, inputSize, cancellationToken).ConfigureAwait(false);
                var nlInputs = BuildNewlineInputs(newlineBehavior);
                totalSent += NativeMethods.SendInput((uint)nlInputs.Length, nlInputs, inputSize);
                continue;
            }

            batch.Add(CreateUnicodeInput(ch, keyUp: false));
            batch.Add(CreateUnicodeInput(ch, keyUp: true));

            if (batch.Count >= 64)
            {
                totalSent += await FlushBatchAsync(batch, inputSize, cancellationToken).ConfigureAwait(false);
            }
        }

        totalSent += await FlushBatchAsync(batch, inputSize, cancellationToken).ConfigureAwait(false);
        return totalSent > 0
            ? new InjectionResult(true, "SendInput")
            : new InjectionResult(false, "SendInput", "Target application rejected simulated input (may require matching elevation).");
    }

    private static async Task<uint> FlushBatchAsync(List<NativeMethods.INPUT> batch, int inputSize, CancellationToken ct)
    {
        if (batch.Count == 0) return 0;
        var arr = batch.ToArray();
        batch.Clear();
        var sent = NativeMethods.SendInput((uint)arr.Length, arr, inputSize);
        if (arr.Length >= 64)
        {
            await Task.Delay(1, ct).ConfigureAwait(false);
        }
        return sent;
    }

    private static async Task<InjectionResult> InjectViaClipboardAsync(
        string text,
        bool restoreClipboard,
        CancellationToken cancellationToken)
    {
        string? previousText = restoreClipboard ? TryGetClipboardText() : null;
        var clipboardText = text.Replace("\n", "\r\n");

        if (!TrySetClipboardText(clipboardText))
        {
            return new InjectionResult(false, "ClipboardPaste", "Could not access Windows clipboard.");
        }

        await Task.Delay(25, cancellationToken).ConfigureAwait(false);

        var inputs = new NativeMethods.INPUT[]
        {
            CreateVirtualKeyInput(NativeMethods.VK_CONTROL, keyUp: false),
            CreateVirtualKeyInput(NativeMethods.VK_V, keyUp: false),
            CreateVirtualKeyInput(NativeMethods.VK_V, keyUp: true),
            CreateVirtualKeyInput(NativeMethods.VK_CONTROL, keyUp: true)
        };

        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        if (restoreClipboard)
        {
            // Restore previous clipboard text only after the target app finishes reading Ctrl+V
            // and only if nothing newer overwrote our payload.
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(320).ConfigureAwait(false);
                    var current = TryGetClipboardText();
                    if (current == clipboardText)
                    {
                        if (previousText is not null)
                        {
                            TrySetClipboardText(previousText);
                        }
                        else
                        {
                            TryClearClipboard();
                        }
                    }
                }
                catch
                {
                    // Best-effort restore
                }
            });
        }

        return sent == (uint)inputs.Length
            ? new InjectionResult(true, "ClipboardPaste")
            : new InjectionResult(false, "ClipboardPaste", "Failed to send Ctrl+V paste shortcut.");
    }

    private static NativeMethods.INPUT[] BuildNewlineInputs(NewlineBehavior behavior) => behavior switch
    {
        NewlineBehavior.ShiftEnter =>
        [
            CreateVirtualKeyInput(NativeMethods.VK_SHIFT, keyUp: false),
            CreateVirtualKeyInput(NativeMethods.VK_RETURN, keyUp: false),
            CreateVirtualKeyInput(NativeMethods.VK_RETURN, keyUp: true),
            CreateVirtualKeyInput(NativeMethods.VK_SHIFT, keyUp: true)
        ],
        NewlineBehavior.Space =>
        [
            CreateUnicodeInput(' ', keyUp: false),
            CreateUnicodeInput(' ', keyUp: true)
        ],
        _ =>
        [
            CreateVirtualKeyInput(NativeMethods.VK_RETURN, keyUp: false),
            CreateVirtualKeyInput(NativeMethods.VK_RETURN, keyUp: true)
        ]
    };

    private static NativeMethods.INPUT CreateUnicodeInput(char ch, bool keyUp) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        U = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = 0,
                wScan = ch,
                dwFlags = NativeMethods.KEYEVENTF_UNICODE | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0),
                time = 0,
                dwExtraInfo = 0
            }
        }
    };

    private static NativeMethods.INPUT CreateVirtualKeyInput(ushort vk, bool keyUp) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        U = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KEYBDINPUT
            {
                wVk = vk,
                wScan = 0,
                dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0,
                time = 0,
                dwExtraInfo = 0
            }
        }
    };

    private static string? TryGetClipboardText()
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            if (NativeMethods.OpenClipboard(nint.Zero))
            {
                try
                {
                    var handle = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                    if (handle == nint.Zero) return null;
                    var ptr = NativeMethods.GlobalLock(handle);
                    if (ptr == nint.Zero) return null;
                    try
                    {
                        return Marshal.PtrToStringUni(ptr);
                    }
                    finally
                    {
                        NativeMethods.GlobalUnlock(handle);
                    }
                }
                finally
                {
                    NativeMethods.CloseClipboard();
                }
            }
            Thread.Sleep(15);
        }
        return null;
    }

    private static bool TrySetClipboardText(string text)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (NativeMethods.OpenClipboard(nint.Zero))
            {
                try
                {
                    NativeMethods.EmptyClipboard();
                    var bytes = (nuint)((text.Length + 1) * sizeof(char));
                    var hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, bytes);
                    if (hGlobal == nint.Zero) return false;

                    var ptr = NativeMethods.GlobalLock(hGlobal);
                    if (ptr == nint.Zero)
                    {
                        NativeMethods.GlobalFree(hGlobal);
                        return false;
                    }

                    try
                    {
                        Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                        Marshal.WriteInt16(ptr, text.Length * sizeof(char), 0);
                    }
                    finally
                    {
                        NativeMethods.GlobalUnlock(hGlobal);
                    }

                    if (NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hGlobal) == nint.Zero)
                    {
                        NativeMethods.GlobalFree(hGlobal);
                        return false;
                    }

                    return true;
                }
                finally
                {
                    NativeMethods.CloseClipboard();
                }
            }
            Thread.Sleep(15);
        }
        return false;
    }

    private static void TryClearClipboard()
    {
        if (!NativeMethods.OpenClipboard(nint.Zero)) return;
        try
        {
            NativeMethods.EmptyClipboard();
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }
}
