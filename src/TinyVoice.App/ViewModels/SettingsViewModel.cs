using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using TinyVoice.App.Services;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;

namespace TinyVoice.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly DictationCoordinator _coordinator;
    private readonly IGlobalHotkeyService _hotkeyService;
    private readonly IStartupService _startupService;
    private readonly ThemeService _themeService;
    private readonly IAudioCaptureService _audioCapture;
    private readonly IModelRepository _modelRepository;
    private bool _loading;

    public ObservableCollection<AudioDeviceInfo> Microphones { get; } = [];
    public HotkeyMode[] HotkeyModes { get; } = [HotkeyMode.Toggle, HotkeyMode.PushToTalk];
    public TextInjectionMode[] InjectionModes { get; } = [TextInjectionMode.Hybrid, TextInjectionMode.UnicodeSendInput, TextInjectionMode.ClipboardPaste, TextInjectionMode.ClipboardOnly];
    public DictationInsertTiming[] InsertTimings { get; } = [DictationInsertTiming.OnSentenceCommit, DictationInsertTiming.OnStop];
    public NewlineBehavior[] NewlineBehaviors { get; } = [NewlineBehavior.Enter, NewlineBehavior.ShiftEnter, NewlineBehavior.Space];
    public AppThemeMode[] ThemeModes { get; } = [AppThemeMode.Dark, AppThemeMode.Light, AppThemeMode.System];
    public OverlayPosition[] OverlayPositions { get; } = [OverlayPosition.BottomCenter, OverlayPosition.TopCenter, OverlayPosition.BottomRight, OverlayPosition.TopRight];

    [ObservableProperty] private string _hotkey = "Ctrl+Alt+Space";
    [ObservableProperty] private HotkeyMode _hotkeyMode = HotkeyMode.Toggle;
    [ObservableProperty] private bool _allowEscapeToCancel = true;
    [ObservableProperty] private string _hotkeyStatus = string.Empty;
    [ObservableProperty] private bool _hotkeyHasError;

    [ObservableProperty] private TextInjectionMode _injectionMode = TextInjectionMode.Hybrid;
    [ObservableProperty] private DictationInsertTiming _insertTiming = DictationInsertTiming.OnSentenceCommit;
    [ObservableProperty] private NewlineBehavior _newlineBehavior = NewlineBehavior.Enter;
    [ObservableProperty] private bool _addTrailingSpace = true;
    [ObservableProperty] private bool _restoreClipboardAfterPaste = true;

    [ObservableProperty] private AudioDeviceInfo? _selectedMicrophone;
    [ObservableProperty] private double _inputGain = 1.0;

    [ObservableProperty] private int _threadCount;
    [ObservableProperty] private int _beamWidth = 4;
    [ObservableProperty] private bool _lowCpuMode;
    [ObservableProperty] private bool _useTinyParParagraphs = true;
    [ObservableProperty] private bool _useTinyLidAutoSelect = true;

    [ObservableProperty] private AppThemeMode _themeMode = AppThemeMode.Dark;
    [ObservableProperty] private bool _showOverlay = true;
    [ObservableProperty] private OverlayPosition _overlayPosition = OverlayPosition.BottomCenter;
    [ObservableProperty] private bool _showPartialTextInOverlay = true;
    [ObservableProperty] private bool _enableSoundCues = true;
    [ObservableProperty] private bool _startMinimizedToTray;
    [ObservableProperty] private bool _minimizeToTrayOnClose = true;
    [ObservableProperty] private bool _launchAtStartup;

    [ObservableProperty] private bool _saveHistory = true;
    [ObservableProperty] private int _maxHistoryEntries = 250;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public int LogicalCoreCount => Environment.ProcessorCount;
    public Action? SettingsApplied { get; set; }

    public SettingsViewModel(
        DictationCoordinator coordinator,
        IGlobalHotkeyService hotkeyService,
        IStartupService startupService,
        ThemeService themeService,
        IAudioCaptureService audioCapture,
        IModelRepository modelRepository)
    {
        _coordinator = coordinator;
        _hotkeyService = hotkeyService;
        _startupService = startupService;
        _themeService = themeService;
        _audioCapture = audioCapture;
        _modelRepository = modelRepository;

        LoadFromSettings();
    }

    public void LoadFromSettings()
    {
        _loading = true;
        try
        {
            var s = _coordinator.Settings;
            Hotkey = s.Hotkey;
            HotkeyMode = s.HotkeyMode;
            AllowEscapeToCancel = s.AllowEscapeToCancel;

            InjectionMode = s.InjectionMode;
            InsertTiming = s.InsertTiming;
            NewlineBehavior = s.NewlineBehavior;
            AddTrailingSpace = s.AddTrailingSpace;
            RestoreClipboardAfterPaste = s.RestoreClipboardAfterPaste;

            Microphones.Clear();
            foreach (var mic in _audioCapture.GetInputDevices())
            {
                Microphones.Add(mic);
            }
            SelectedMicrophone = Microphones.FirstOrDefault(m => m.Id == s.SelectedMicrophoneId)
                                 ?? Microphones.FirstOrDefault(m => m.IsDefault)
                                 ?? Microphones.FirstOrDefault();
            InputGain = s.InputGain;

            ThreadCount = s.ThreadCount;
            BeamWidth = s.BeamWidth;
            LowCpuMode = s.LowCpuMode;
            UseTinyParParagraphs = s.UseTinyParParagraphs;
            UseTinyLidAutoSelect = s.UseTinyLidAutoSelect;

            ThemeMode = s.ThemeMode;
            ShowOverlay = s.ShowOverlay;
            OverlayPosition = s.OverlayPosition;
            ShowPartialTextInOverlay = s.ShowPartialTextInOverlay;
            EnableSoundCues = s.EnableSoundCues;
            StartMinimizedToTray = s.StartMinimizedToTray;
            MinimizeToTrayOnClose = s.MinimizeToTrayOnClose;
            LaunchAtStartup = _startupService.IsEnabled();

            SaveHistory = s.SaveHistory;
            MaxHistoryEntries = s.MaxHistoryEntries;

            UpdateHotkeyStatus();
        }
        finally
        {
            _loading = false;
        }
    }

    public void UpdateHotkeyStatus()
    {
        if (_hotkeyService.IsRegistered)
        {
            HotkeyHasError = false;
            HotkeyStatus = $"Active: {Hotkey} ({(HotkeyMode == HotkeyMode.PushToTalk ? "Hold to Talk" : "Toggle")})";
        }
        else
        {
            HotkeyHasError = true;
            HotkeyStatus = _hotkeyService.LastError ?? "Shortcut is not currently active.";
        }
    }

    [RelayCommand]
    private void ApplyHotkey()
    {
        SaveChanges(reRegisterHotkey: true);
    }

    [RelayCommand]
    private async Task SaveAndReloadEngineAsync()
    {
        SaveChanges(reRegisterHotkey: true);
        if (_coordinator.LoadedModel is not null)
        {
            StatusMessage = "Applying engine settings…";
            await _coordinator.LoadModelAsync(_coordinator.LoadedModel.ModelId);
            StatusMessage = "Engine settings applied.";
        }
    }

    [RelayCommand]
    private void SetPresetHotkey(string gesture)
    {
        Hotkey = gesture;
        if (gesture is "RightAlt" or "RightCtrl" or "F9")
        {
            HotkeyMode = HotkeyMode.PushToTalk;
        }
        SaveChanges(reRegisterHotkey: true);
    }

    partial void OnThemeModeChanged(AppThemeMode value)
    {
        if (_loading) return;
        _themeService.ApplyTheme(value);
        SaveChanges(reRegisterHotkey: false);
    }

    partial void OnInjectionModeChanged(TextInjectionMode value) { if (!_loading) SaveChanges(false); }
    partial void OnInsertTimingChanged(DictationInsertTiming value) { if (!_loading) SaveChanges(false); }
    partial void OnNewlineBehaviorChanged(NewlineBehavior value) { if (!_loading) SaveChanges(false); }
    partial void OnAddTrailingSpaceChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnRestoreClipboardAfterPasteChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnSelectedMicrophoneChanged(AudioDeviceInfo? value) { if (!_loading) SaveChanges(false); }
    partial void OnInputGainChanged(double value) { if (!_loading) SaveChanges(false); }
    partial void OnBeamWidthChanged(int value) { if (!_loading) SaveChanges(false); }
    partial void OnLowCpuModeChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnShowOverlayChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnOverlayPositionChanged(OverlayPosition value) { if (!_loading) SaveChanges(false); }
    partial void OnShowPartialTextInOverlayChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnEnableSoundCuesChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnStartMinimizedToTrayChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnMinimizeToTrayOnCloseChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnSaveHistoryChanged(bool value) { if (!_loading) SaveChanges(false); }
    partial void OnMaxHistoryEntriesChanged(int value) { if (!_loading) SaveChanges(false); }
    partial void OnHotkeyModeChanged(HotkeyMode value) { if (!_loading) SaveChanges(reRegisterHotkey: true); }
    partial void OnAllowEscapeToCancelChanged(bool value) { if (!_loading) SaveChanges(reRegisterHotkey: true); }

    partial void OnLaunchAtStartupChanged(bool value)
    {
        if (_loading) return;
        try
        {
            _startupService.SetEnabled(value);
            SaveChanges(false);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not update startup entry: {ex.Message}";
        }
    }

    partial void OnUseTinyParParagraphsChanged(bool value)
    {
        if (_loading) return;
        SaveChanges(false);
        if (value && !_modelRepository.IsInstalled(LanguageCatalog.TinyParModelId))
        {
            StatusMessage = "Download 'TinyPar (Smart Paragraphs)' in Models to enable automatic paragraphs.";
        }
        else if (_coordinator.LoadedModel is not null)
        {
            _ = _coordinator.LoadModelAsync(_coordinator.LoadedModel.ModelId);
        }
    }

    partial void OnUseTinyLidAutoSelectChanged(bool value)
    {
        if (_loading) return;
        SaveChanges(false);
        if (value && !_modelRepository.IsInstalled(LanguageCatalog.TinyLidModelId))
        {
            StatusMessage = "Download 'TinyLID (Language ID)' in Models to enable automatic spoken language detection.";
        }
        else if (_coordinator.LoadedModel is not null)
        {
            _ = _coordinator.LoadModelAsync(_coordinator.LoadedModel.ModelId);
        }
    }

    public void SaveChanges(bool reRegisterHotkey)
    {
        var s = _coordinator.Settings.Clone();
        s.Hotkey = Hotkey;
        s.HotkeyMode = HotkeyMode;
        s.AllowEscapeToCancel = AllowEscapeToCancel;
        s.InjectionMode = InjectionMode;
        s.InsertTiming = InsertTiming;
        s.NewlineBehavior = NewlineBehavior;
        s.AddTrailingSpace = AddTrailingSpace;
        s.RestoreClipboardAfterPaste = RestoreClipboardAfterPaste;
        s.SelectedMicrophoneId = SelectedMicrophone?.Id;
        s.InputGain = (float)Math.Clamp(InputGain, 0.3, 3.0);
        s.ThreadCount = Math.Clamp(ThreadCount, 0, 16);
        s.BeamWidth = Math.Clamp(BeamWidth, 1, 8);
        s.LowCpuMode = LowCpuMode;
        s.UseTinyParParagraphs = UseTinyParParagraphs;
        s.UseTinyLidAutoSelect = UseTinyLidAutoSelect;
        s.ThemeMode = ThemeMode;
        s.ShowOverlay = ShowOverlay;
        s.OverlayPosition = OverlayPosition;
        s.ShowPartialTextInOverlay = ShowPartialTextInOverlay;
        s.EnableSoundCues = EnableSoundCues;
        s.StartMinimizedToTray = StartMinimizedToTray;
        s.MinimizeToTrayOnClose = MinimizeToTrayOnClose;
        s.LaunchAtStartup = LaunchAtStartup;
        s.SaveHistory = SaveHistory;
        s.MaxHistoryEntries = Math.Clamp(MaxHistoryEntries, 20, 2000);

        _coordinator.UpdateSettings(s);

        if (reRegisterHotkey)
        {
            _hotkeyService.Register(s.Hotkey, s.HotkeyMode, s.AllowEscapeToCancel);
            UpdateHotkeyStatus();
        }

        StatusMessage = "Settings saved.";
        SettingsApplied?.Invoke();
    }
}
