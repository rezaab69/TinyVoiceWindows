using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TinyVoice.App.Services;

/// <summary>
/// Applies native Windows 10/11 DWM visual attributes (dark mode frame, rounded corners,
/// and Mica system backdrop when supported by the OS build) without fragile hacks.
/// </summary>
public static class WindowBackdropHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwaMicaEffectLegacy = 1029;

    private const int DwmwcpRound = 2;
    private const int DwmsbtMainWindow = 2; // Mica

    public static int OsBuild => Environment.OSVersion.Version.Build;
    public static bool IsWindows11 => OsBuild >= 22000;
    public static bool IsMicaBackdropApiSupported => OsBuild >= 22621;

    /// <summary>
    /// Applies DWM dark mode, optional rounded corners, and optional Mica backdrop.
    /// Returns true if a native Mica backdrop is active on the window.
    /// </summary>
    public static bool Apply(Window window, bool isDark, bool enableMica)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == nint.Zero)
        {
            return false;
        }

        // Dark / light immersive frame (Windows 10 2004+ and Windows 11)
        if (OsBuild >= 19041)
        {
            var useDark = isDark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
        }

        if (!IsWindows11)
        {
            return false;
        }

        // Native rounded corners (Windows 11)
        var cornerPref = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

        if (!enableMica)
        {
            return false;
        }

        if (IsMicaBackdropApiSupported)
        {
            var backdrop = DwmsbtMainWindow;
            return DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int)) == 0;
        }

        // Windows 11 21H2 fallback (build 22000–22620)
        var enable = 1;
        return DwmSetWindowAttribute(hwnd, DwmwaMicaEffectLegacy, ref enable, sizeof(int)) == 0;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        nint hwnd,
        int attr,
        ref int attrValue,
        int attrSize);
}
