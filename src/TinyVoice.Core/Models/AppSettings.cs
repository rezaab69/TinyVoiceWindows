namespace TinyVoice.Core.Models;

public enum HotkeyMode
{
    Toggle,
    PushToTalk
}

public enum TextInjectionMode
{
    /// <summary>Use Unicode SendInput for short segments and clipboard paste for long/multiline text.</summary>
    Hybrid,
    /// <summary>Send Unicode keystrokes directly via Win32 SendInput without touching the clipboard.</summary>
    UnicodeSendInput,
    /// <summary>Copy text to clipboard and paste with Ctrl+V, preserving the previous clipboard text.</summary>
    ClipboardPaste,
    /// <summary>Only place dictated text in the scratchpad and copy to clipboard on stop.</summary>
    ClipboardOnly
}

public enum DictationInsertTiming
{
    /// <summary>Insert finalized sentences automatically as pauses occur while showing live partials in the overlay.</summary>
    OnSentenceCommit,
    /// <summary>Wait until dictation stops, then insert the full paragraph-formatted transcript at once.</summary>
    OnStop
}

public enum NewlineBehavior
{
    Enter,
    ShiftEnter,
    Space
}

public enum AppThemeMode
{
    System,
    Dark,
    Light
}

public enum OverlayPosition
{
    BottomCenter,
    TopCenter,
    BottomRight,
    TopRight
}

public sealed class AppSettings
{
    // Hotkey & activation
    public string Hotkey { get; set; } = "Ctrl+Alt+Space";
    public HotkeyMode HotkeyMode { get; set; } = HotkeyMode.Toggle;
    public bool AllowEscapeToCancel { get; set; } = true;

    // Model & language
    public string? ActiveModelId { get; set; }
    /// <summary>Empty string or "auto" means allow all languages in the active pack.</summary>
    public string ActiveLanguageCode { get; set; } = "auto";
    public bool UseTinyParParagraphs { get; set; } = true;
    public bool UseTinyLidAutoSelect { get; set; } = true;

    // Inference performance
    public int ThreadCount { get; set; } = 0; // 0 = auto (half of logical cores, clamped 2..4)
    public int BeamWidth { get; set; } = 4;   // 1 = greedy fastest, 4 = accurate default
    public bool LowCpuMode { get; set; } = false;

    // Audio
    public string? SelectedMicrophoneId { get; set; }
    public float InputGain { get; set; } = 1.0f;

    // Text injection
    public TextInjectionMode InjectionMode { get; set; } = TextInjectionMode.Hybrid;
    public DictationInsertTiming InsertTiming { get; set; } = DictationInsertTiming.OnSentenceCommit;
    public NewlineBehavior NewlineBehavior { get; set; } = NewlineBehavior.Enter;
    public bool AddTrailingSpace { get; set; } = true;
    public bool RestoreClipboardAfterPaste { get; set; } = true;

    // Overlay & UX
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.Dark;
    public bool ShowOverlay { get; set; } = true;
    public OverlayPosition OverlayPosition { get; set; } = OverlayPosition.BottomCenter;
    public bool ShowPartialTextInOverlay { get; set; } = true;
    public bool EnableSoundCues { get; set; } = true;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool LaunchAtStartup { get; set; } = false;

    // Privacy & history
    public bool SaveHistory { get; set; } = true;
    public int MaxHistoryEntries { get; set; } = 250;

    // Custom storage override (optional)
    public string? CustomModelsDirectory { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public int ResolveThreadCount()
    {
        if (ThreadCount > 0)
        {
            return Math.Clamp(ThreadCount, 1, 16);
        }
        return Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
    }
}
