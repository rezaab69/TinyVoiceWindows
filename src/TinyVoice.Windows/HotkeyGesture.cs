namespace TinyVoice.Windows;

/// <summary>
/// Represents a parsed global keyboard shortcut (combo or standalone key for push-to-talk).
/// </summary>
public sealed record HotkeyGesture(
    bool Ctrl,
    bool Alt,
    bool Shift,
    bool Win,
    ushort VirtualKey,
    string DisplayText)
{
    public bool IsModifierOnly =>
        VirtualKey is NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or NativeMethods.VK_CONTROL
            or NativeMethods.VK_LMENU or NativeMethods.VK_RMENU or NativeMethods.VK_MENU
            or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or NativeMethods.VK_SHIFT
            or NativeMethods.VK_LWIN or NativeMethods.VK_RWIN;

    internal uint ToWin32Modifiers()
    {
        uint mods = NativeMethods.MOD_NOREPEAT;
        if (Ctrl) mods |= NativeMethods.MOD_CONTROL;
        if (Alt) mods |= NativeMethods.MOD_ALT;
        if (Shift) mods |= NativeMethods.MOD_SHIFT;
        if (Win) mods |= NativeMethods.MOD_WIN;
        return mods;
    }

    public static bool TryParse(string? text, out HotkeyGesture? gesture, out string? error)
    {
        gesture = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "Shortcut cannot be empty.";
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool ctrl = false, alt = false, shift = false, win = false;
        ushort vk = 0;

        foreach (var raw in parts)
        {
            var token = raw.ToUpperInvariant();
            switch (token)
            {
                case "CTRL":
                case "CONTROL":
                    ctrl = true;
                    break;
                case "ALT":
                    alt = true;
                    break;
                case "SHIFT":
                    shift = true;
                    break;
                case "WIN":
                case "WINDOWS":
                case "META":
                    win = true;
                    break;
                default:
                    if (vk != 0)
                    {
                        error = $"Multiple trigger keys specified in '{text}'.";
                        return false;
                    }
                    if (!TryParseVirtualKey(token, out vk))
                    {
                        error = $"Unrecognized key '{raw}'.";
                        return false;
                    }
                    break;
            }
        }

        // Allow standalone modifier-only shortcuts like "RightAlt" or "RightCtrl" (handled as key above)
        if (vk == 0)
        {
            error = "Include a main key (e.g., Space, V, F9, RightAlt, or RightCtrl).";
            return false;
        }

        gesture = new HotkeyGesture(ctrl, alt, shift, win, vk, Format(ctrl, alt, shift, win, vk));
        return true;
    }

    public static string Format(bool ctrl, bool alt, bool shift, bool win, ushort vk)
    {
        var parts = new List<string>(5);
        if (ctrl && vk is not (NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or NativeMethods.VK_CONTROL)) parts.Add("Ctrl");
        if (alt && vk is not (NativeMethods.VK_LMENU or NativeMethods.VK_RMENU or NativeMethods.VK_MENU)) parts.Add("Alt");
        if (shift && vk is not (NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or NativeMethods.VK_SHIFT)) parts.Add("Shift");
        if (win && vk is not (NativeMethods.VK_LWIN or NativeMethods.VK_RWIN)) parts.Add("Win");
        parts.Add(FormatVirtualKey(vk));
        return string.Join('+', parts);
    }

    public static string FormatVirtualKey(ushort vk) => vk switch
    {
        0x20 => "Space",
        0x09 => "Tab",
        0x0D => "Enter",
        0x14 => "CapsLock",
        0x13 => "Pause",
        0x2D => "Insert",
        0x2E => "Delete",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0xC0 => "`",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        NativeMethods.VK_LCONTROL => "LeftCtrl",
        NativeMethods.VK_RCONTROL => "RightCtrl",
        NativeMethods.VK_LMENU => "LeftAlt",
        NativeMethods.VK_RMENU => "RightAlt",
        NativeMethods.VK_LSHIFT => "LeftShift",
        NativeMethods.VK_RSHIFT => "RightShift",
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        _ => $"Key0x{vk:X2}"
    };

    private static bool TryParseVirtualKey(string token, out ushort vk)
    {
        vk = token switch
        {
            "SPACE" => 0x20,
            "TAB" => 0x09,
            "ENTER" or "RETURN" => 0x0D,
            "CAPSLOCK" or "CAPS" => 0x14,
            "PAUSE" or "BREAK" => 0x13,
            "INSERT" or "INS" => 0x2D,
            "DELETE" or "DEL" => 0x2E,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "LEFTCTRL" or "LCTRL" => NativeMethods.VK_LCONTROL,
            "RIGHTCTRL" or "RCTRL" => NativeMethods.VK_RCONTROL,
            "LEFTALT" or "LALT" => NativeMethods.VK_LMENU,
            "RIGHTALT" or "RALT" => NativeMethods.VK_RMENU,
            "LEFTSHIFT" or "LSHIFT" => NativeMethods.VK_LSHIFT,
            "RIGHTSHIFT" or "RSHIFT" => NativeMethods.VK_RSHIFT,
            "`" or "TILDE" or "OEM3" => 0xC0,
            ";" or "SEMICOLON" => 0xBA,
            "=" or "PLUS" => 0xBB,
            "," or "COMMA" => 0xBC,
            "-" or "MINUS" => 0xBD,
            "." or "PERIOD" => 0xBE,
            "/" or "SLASH" => 0xBF,
            "[" => 0xDB,
            "\\" => 0xDC,
            "]" => 0xDD,
            "'" => 0xDE,
            _ => 0
        };

        if (vk != 0) return true;

        if (token.Length == 1)
        {
            var ch = token[0];
            if (ch is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            {
                vk = ch;
                return true;
            }
        }

        if (token.StartsWith('F') && int.TryParse(token[1..], out var fn) && fn is >= 1 and <= 24)
        {
            vk = (ushort)(0x6F + fn);
            return true;
        }

        return false;
    }
}
