using System.Runtime.InteropServices;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;

namespace TinyVoice.Windows;

/// <summary>
/// Manages system-wide keyboard shortcuts using RegisterHotKey (Toggle mode)
/// and a lightweight WH_KEYBOARD_LL hook (Push-to-Talk mode and optional Escape cancel).
/// Runs on a dedicated message-loop thread so it never depends on the WPF window handle.
/// </summary>
public sealed class GlobalHotkeyService : IGlobalHotkeyService
{
    private const int HotkeyId = 0x5456; // "TV"

    private readonly object _lock = new();
    private readonly ManualResetEventSlim _threadReady = new(false);
    private readonly NativeMethods.LowLevelKeyboardProc _hookProc;
    private Thread? _pumpThread;
    private uint _pumpThreadId;
    private nint _hookHandle;
    private bool _registerHotKeyActive;
    private bool _disposed;

    private HotkeyGesture? _activeGesture;
    private HotkeyMode _activeMode = HotkeyMode.Toggle;
    private bool _captureEscape = true;
    private volatile bool _isHeldDown;
    private volatile bool _isListeningEscape;

    public bool IsRegistered { get; private set; }
    public string? LastError { get; private set; }

    public event EventHandler? HotkeyPressed;
    public event EventHandler? HotkeyReleased;
    public event EventHandler? EscapePressed;

    public GlobalHotkeyService()
    {
        _hookProc = HookCallback;
    }

    /// <summary>
    /// Allows the coordinator to limit Escape cancellation to when dictation is actively listening.
    /// </summary>
    public void SetEscapeActive(bool active) => _isListeningEscape = active;

    public bool Register(string gestureText, HotkeyMode mode, bool captureEscape)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!HotkeyGesture.TryParse(gestureText, out var gesture, out var parseError) || gesture is null)
        {
            Unregister();
            LastError = parseError ?? "Invalid shortcut.";
            return false;
        }

        lock (_lock)
        {
            EnsurePumpThread();
            var tcs = new TaskCompletionSource<(bool ok, string? err)>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingResult = tcs;
            _pendingGesture = gesture;
            _pendingMode = mode;
            _pendingCaptureEscape = captureEscape;

            NativeMethods.PostThreadMessage(_pumpThreadId, NativeMethods.WM_APP_REGISTER, 0, 0);
            var (ok, err) = tcs.Task.GetAwaiter().GetResult();

            IsRegistered = ok;
            LastError = err;
            return ok;
        }
    }

    public void Unregister()
    {
        lock (_lock)
        {
            if (_pumpThreadId == 0)
            {
                IsRegistered = false;
                return;
            }

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingUnregister = tcs;
            NativeMethods.PostThreadMessage(_pumpThreadId, NativeMethods.WM_APP_UNREGISTER, 0, 0);
            tcs.Task.Wait(TimeSpan.FromSeconds(2));
            IsRegistered = false;
        }
    }

    private TaskCompletionSource<(bool ok, string? err)>? _pendingResult;
    private TaskCompletionSource<bool>? _pendingUnregister;
    private HotkeyGesture? _pendingGesture;
    private HotkeyMode _pendingMode;
    private bool _pendingCaptureEscape;

    private void EnsurePumpThread()
    {
        if (_pumpThread is { IsAlive: true })
        {
            return;
        }

        _threadReady.Reset();
        _pumpThread = new Thread(PumpLoop)
        {
            Name = "TinyVoice.HotkeyPump",
            IsBackground = true
        };
        _pumpThread.Start();
        _threadReady.Wait(TimeSpan.FromSeconds(3));
    }

    private void PumpLoop()
    {
        _pumpThreadId = NativeMethods.GetCurrentThreadId();
        // Force creation of the thread message queue before signaling ready.
        NativeMethods.PeekMessage(out _, nint.Zero, 0, 0, 0);
        _threadReady.Set();

        while (NativeMethods.GetMessage(out var msg, nint.Zero, 0, 0) > 0)
        {
            switch (msg.message)
            {
                case NativeMethods.WM_HOTKEY when (int)msg.wParam == HotkeyId:
                    ThreadPool.QueueUserWorkItem(_ => HotkeyPressed?.Invoke(this, EventArgs.Empty));
                    break;

                case NativeMethods.WM_APP_REGISTER:
                    HandleRegisterOnPumpThread();
                    break;

                case NativeMethods.WM_APP_UNREGISTER:
                    HandleUnregisterOnPumpThread();
                    _pendingUnregister?.TrySetResult(true);
                    break;

                case NativeMethods.WM_APP_STOP:
                    HandleUnregisterOnPumpThread();
                    return;

                default:
                    NativeMethods.TranslateMessage(ref msg);
                    NativeMethods.DispatchMessage(ref msg);
                    break;
            }
        }

        HandleUnregisterOnPumpThread();
    }

    private void HandleRegisterOnPumpThread()
    {
        HandleUnregisterOnPumpThread();

        var gesture = _pendingGesture;
        var mode = _pendingMode;
        var captureEscape = _pendingCaptureEscape;

        if (gesture is null)
        {
            _pendingResult?.TrySetResult((false, "No shortcut specified."));
            return;
        }

        _activeGesture = gesture;
        _activeMode = mode;
        _captureEscape = captureEscape;
        _isHeldDown = false;

        var needsHook = mode == HotkeyMode.PushToTalk || gesture.IsModifierOnly || captureEscape;
        var ok = true;
        string? err = null;

        if (mode == HotkeyMode.Toggle && !gesture.IsModifierOnly)
        {
            if (NativeMethods.RegisterHotKey(nint.Zero, HotkeyId, gesture.ToWin32Modifiers(), gesture.VirtualKey))
            {
                _registerHotKeyActive = true;
            }
            else
            {
                var winErr = Marshal.GetLastWin32Error();
                ok = false;
                err = winErr == 1409
                    ? $"Shortcut '{gesture.DisplayText}' is already registered by another app."
                    : $"Could not register shortcut '{gesture.DisplayText}' (Win32 error {winErr}).";
            }
        }

        if (ok && needsHook)
        {
            var mod = NativeMethods.GetModuleHandle(null);
            _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _hookProc, mod, 0);
            if (_hookHandle == nint.Zero)
            {
                var winErr = Marshal.GetLastWin32Error();
                if (!_registerHotKeyActive)
                {
                    ok = false;
                    err = $"Could not install keyboard hook (Win32 error {winErr}).";
                }
            }
        }

        _pendingResult?.TrySetResult((ok, err));
    }

    private void HandleUnregisterOnPumpThread()
    {
        if (_registerHotKeyActive)
        {
            NativeMethods.UnregisterHotKey(nint.Zero, HotkeyId);
            _registerHotKeyActive = false;
        }

        if (_hookHandle != nint.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = nint.Zero;
        }

        _activeGesture = null;
        _isHeldDown = false;
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            var msg = (int)wParam;
            var isKeyDown = msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN;
            var isKeyUp = msg is NativeMethods.WM_KEYUP or NativeMethods.WM_SYSKEYUP;

            var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            var vk = (ushort)kb.vkCode;

            // Escape cancellation only while actively listening
            if (_captureEscape && _isListeningEscape && isKeyDown && vk == NativeMethods.VK_ESCAPE)
            {
                ThreadPool.QueueUserWorkItem(_ => EscapePressed?.Invoke(this, EventArgs.Empty));
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
            }

            var gesture = _activeGesture;
            if (gesture is not null && (_activeMode == HotkeyMode.PushToTalk || gesture.IsModifierOnly))
            {
                if (isKeyDown && vk == gesture.VirtualKey && !_isHeldDown && ModifiersMatch(gesture))
                {
                    _isHeldDown = true;
                    ThreadPool.QueueUserWorkItem(_ => HotkeyPressed?.Invoke(this, EventArgs.Empty));
                    // Suppress trigger key in Push-to-Talk only when it isn't a standalone modifier
                    if (!gesture.IsModifierOnly && (gesture.Ctrl || gesture.Alt || gesture.Shift || gesture.Win))
                    {
                        return (nint)1;
                    }
                }
                else if (isKeyDown && vk == gesture.VirtualKey && _isHeldDown
                         && !gesture.IsModifierOnly && (gesture.Ctrl || gesture.Alt || gesture.Shift || gesture.Win))
                {
                    // Suppress key-repeat while holding Push-to-Talk combo
                    return (nint)1;
                }
                else if (isKeyUp && _isHeldDown && (vk == gesture.VirtualKey || IsRequiredModifier(gesture, vk)))
                {
                    _isHeldDown = false;
                    if (_activeMode == HotkeyMode.PushToTalk)
                    {
                        ThreadPool.QueueUserWorkItem(_ => HotkeyReleased?.Invoke(this, EventArgs.Empty));
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private static bool ModifiersMatch(HotkeyGesture gesture)
    {
        if (gesture.IsModifierOnly)
        {
            return true;
        }

        var ctrlDown = IsKeyPressed(NativeMethods.VK_CONTROL);
        var altDown = IsKeyPressed(NativeMethods.VK_MENU);
        var shiftDown = IsKeyPressed(NativeMethods.VK_SHIFT);
        var winDown = IsKeyPressed(NativeMethods.VK_LWIN) || IsKeyPressed(NativeMethods.VK_RWIN);

        return ctrlDown == gesture.Ctrl
               && altDown == gesture.Alt
               && shiftDown == gesture.Shift
               && winDown == gesture.Win;
    }

    private static bool IsRequiredModifier(HotkeyGesture gesture, ushort vk) =>
        (gesture.Ctrl && vk is NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or NativeMethods.VK_CONTROL)
        || (gesture.Alt && vk is NativeMethods.VK_LMENU or NativeMethods.VK_RMENU or NativeMethods.VK_MENU)
        || (gesture.Shift && vk is NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or NativeMethods.VK_SHIFT)
        || (gesture.Win && vk is NativeMethods.VK_LWIN or NativeMethods.VK_RWIN);

    private static bool IsKeyPressed(ushort vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_pumpThreadId != 0)
        {
            NativeMethods.PostThreadMessage(_pumpThreadId, NativeMethods.WM_APP_STOP, 0, 0);
            _pumpThread?.Join(TimeSpan.FromSeconds(2));
            _pumpThreadId = 0;
        }

        _threadReady.Dispose();
    }
}
