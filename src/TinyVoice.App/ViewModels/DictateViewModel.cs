using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Windows;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;

namespace TinyVoice.App.ViewModels;

public sealed partial class DictateViewModel : ObservableObject
{
    private readonly DictationCoordinator _coordinator;
    private readonly IModelRepository _modelRepository;
    private readonly IAudioCaptureService _audioCapture;
    private readonly ITextInjector _textInjector;
    private bool _suppressSelectionEvents;

    public ObservableCollection<AudioDeviceInfo> Microphones { get; } = [];
    public ObservableCollection<ModelCatalogEntry> InstalledSpeechModels { get; } = [];
    public ObservableCollection<LanguageOption> LanguageOptions { get; } = [];

    [ObservableProperty] private DictationState _state = DictationState.NoModel;
    [ObservableProperty] private string _statusMessage = "Download a model to begin.";
    [ObservableProperty] private string _actionButtonText = "Start Dictation";
    [ObservableProperty] private bool _canToggleDictation;
    [ObservableProperty] private bool _isListening;
    [ObservableProperty] private bool _isNoModel;
    [ObservableProperty] private double _audioLevel;
    [ObservableProperty] private string _committedText = string.Empty;
    [ObservableProperty] private string _partialText = string.Empty;
    [ObservableProperty] private bool _isRightToLeft;
    [ObservableProperty] private string _hotkeyDisplay = "Ctrl+Alt+Space";
    [ObservableProperty] private string _hotkeyModeLabel = "Toggle";
    [ObservableProperty] private string _activeTargetApp = "Any Windows app";
    [ObservableProperty] private string _currentLanguageBadge = "—";
    [ObservableProperty] private string _lastInjectionStatus = string.Empty;
    [ObservableProperty] private bool _lastInjectionFailed;
    [ObservableProperty] private bool _hasTranscript;
    [ObservableProperty] private string _elapsedText = "00:00";

    [ObservableProperty] private AudioDeviceInfo? _selectedMicrophone;
    [ObservableProperty] private ModelCatalogEntry? _selectedModel;
    [ObservableProperty] private LanguageOption? _selectedLanguage;

    public Action? NavigateToModelsAction { get; set; }

    public DictateViewModel(
        DictationCoordinator coordinator,
        IModelRepository modelRepository,
        IAudioCaptureService audioCapture,
        ITextInjector textInjector)
    {
        _coordinator = coordinator;
        _modelRepository = modelRepository;
        _audioCapture = audioCapture;
        _textInjector = textInjector;

        RefreshMicrophones();
        RefreshModelsAndLanguages();
        SyncFromCoordinator();
    }

    public void RefreshMicrophones()
    {
        _suppressSelectionEvents = true;
        try
        {
            Microphones.Clear();
            foreach (var mic in _audioCapture.GetInputDevices())
            {
                Microphones.Add(mic);
            }

            var wantedId = _coordinator.Settings.SelectedMicrophoneId;
            SelectedMicrophone = Microphones.FirstOrDefault(m => m.Id == wantedId)
                                 ?? Microphones.FirstOrDefault(m => m.IsDefault)
                                 ?? Microphones.FirstOrDefault();
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    public void RefreshModelsAndLanguages()
    {
        _suppressSelectionEvents = true;
        try
        {
            var installed = _modelRepository.GetInstalledModels();
            InstalledSpeechModels.Clear();
            foreach (var entry in _modelRepository.GetCatalog()
                         .Where(e => e.Kind == ModelArtifactKind.SpeechModel && installed.ContainsKey(e.Id)))
            {
                InstalledSpeechModels.Add(entry);
            }

            var activeId = _coordinator.LoadedModel?.ModelId ?? _coordinator.Settings.ActiveModelId;
            SelectedModel = InstalledSpeechModels.FirstOrDefault(m => m.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase))
                            ?? InstalledSpeechModels.FirstOrDefault();

            LanguageOptions.Clear();
            var loaded = _coordinator.LoadedModel;
            if (loaded is not null)
            {
                if (loaded.Languages.Count > 1)
                {
                    LanguageOptions.Add(new LanguageOption("auto", "Auto-detect"));
                }
                foreach (var lang in loaded.Languages)
                {
                    LanguageOptions.Add(new LanguageOption(lang, LanguageCatalog.GetLanguageDisplayName(lang)));
                }
            }
            else if (SelectedModel is not null)
            {
                if (SelectedModel.Languages.Length > 1)
                {
                    LanguageOptions.Add(new LanguageOption("auto", "Auto-detect"));
                }
                foreach (var lang in SelectedModel.Languages)
                {
                    LanguageOptions.Add(new LanguageOption(lang, LanguageCatalog.GetLanguageDisplayName(lang)));
                }
            }

            var activeLang = _coordinator.Settings.ActiveLanguageCode;
            SelectedLanguage = LanguageOptions.FirstOrDefault(l => l.Code.Equals(activeLang, StringComparison.OrdinalIgnoreCase))
                               ?? LanguageOptions.FirstOrDefault();
        }
        finally
        {
            _suppressSelectionEvents = false;
        }
    }

    public void SyncFromCoordinator()
    {
        State = _coordinator.State;
        StatusMessage = _coordinator.StatusMessage;
        IsListening = State == DictationState.Listening;
        IsNoModel = State == DictationState.NoModel;
        CanToggleDictation = State is DictationState.Idle or DictationState.Listening or DictationState.Error
                             && _coordinator.LoadedModel is not null;
        ActionButtonText = State switch
        {
            DictationState.Listening => "Stop Dictation",
            DictationState.Finalizing => "Finalizing…",
            DictationState.LoadingModel => "Loading…",
            _ => "Start Dictation"
        };

        HotkeyDisplay = _coordinator.Settings.Hotkey;
        HotkeyModeLabel = _coordinator.Settings.HotkeyMode == HotkeyMode.PushToTalk ? "Hold to Talk" : "Toggle";
        ActiveTargetApp = string.IsNullOrWhiteSpace(_coordinator.TargetWindowTitle)
            ? "Any focused Windows app"
            : _coordinator.TargetWindowTitle!;

        CurrentLanguageBadge = string.IsNullOrWhiteSpace(_coordinator.CurrentLanguage)
            ? "—"
            : $"{LanguageCatalog.GetLanguageDisplayName(_coordinator.CurrentLanguage)} ({_coordinator.CurrentLanguage.ToUpperInvariant()})";

        CommittedText = _coordinator.CommittedText;
        PartialText = _coordinator.PartialText;
        IsRightToLeft = _coordinator.IsRightToLeft;
        HasTranscript = !string.IsNullOrWhiteSpace(CommittedText) || !string.IsNullOrWhiteSpace(PartialText);

        var el = _coordinator.Elapsed;
        ElapsedText = $"{(int)el.TotalMinutes:00}:{el.Seconds:00}";
    }

    public void UpdateInjectionFeedback(InjectionResult result)
    {
        LastInjectionFailed = !result.Success;
        LastInjectionStatus = result.Success
            ? $"Inserted via {result.MethodUsed}"
            : result.ErrorMessage ?? "Injection failed";
    }

    partial void OnSelectedMicrophoneChanged(AudioDeviceInfo? value)
    {
        if (_suppressSelectionEvents || value is null) return;
        var s = _coordinator.Settings.Clone();
        s.SelectedMicrophoneId = value.Id;
        _coordinator.UpdateSettings(s);
    }

    partial void OnSelectedModelChanged(ModelCatalogEntry? value)
    {
        if (_suppressSelectionEvents || value is null) return;
        if (string.Equals(_coordinator.LoadedModel?.ModelId, value.Id, StringComparison.OrdinalIgnoreCase)) return;
        _ = LoadSelectedModelAsync(value.Id);
    }

    partial void OnSelectedLanguageChanged(LanguageOption? value)
    {
        if (_suppressSelectionEvents || value is null) return;
        var s = _coordinator.Settings.Clone();
        s.ActiveLanguageCode = value.Code;
        _coordinator.UpdateSettings(s);
        SyncFromCoordinator();
    }

    private async Task LoadSelectedModelAsync(string modelId)
    {
        await _coordinator.LoadModelAsync(modelId);
        RefreshModelsAndLanguages();
        SyncFromCoordinator();
    }

    [RelayCommand]
    private async Task ToggleDictationAsync()
    {
        if (IsNoModel)
        {
            NavigateToModelsAction?.Invoke();
            return;
        }
        await _coordinator.ToggleDictationAsync();
    }

    [RelayCommand]
    private async Task CancelDictationAsync() => await _coordinator.CancelDictationAsync();

    [RelayCommand]
    private void CopyTranscript()
    {
        var full = TextFormatter.AppendSegment(CommittedText, PartialText).Trim();
        if (!string.IsNullOrEmpty(full))
        {
            _textInjector.CopyToClipboard(full);
            LastInjectionFailed = false;
            LastInjectionStatus = "Copied to clipboard";
        }
    }

    [RelayCommand]
    private void ClearTranscript()
    {
        _coordinator.ClearScratchpad();
        LastInjectionFailed = false;
        LastInjectionStatus = string.Empty;
    }

    [RelayCommand]
    private void OpenModels() => NavigateToModelsAction?.Invoke();
}
