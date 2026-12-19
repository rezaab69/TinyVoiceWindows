using CommunityToolkit.Mvvm.ComponentModel;
using TinyVoice.Core.Models;

namespace TinyVoice.App.ViewModels;

public sealed record LanguageOption(string Code, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed partial class OverlayViewModel : ObservableObject
{
    [ObservableProperty] private DictationState _state = DictationState.Idle;
    [ObservableProperty] private string _statusLabel = "Listening…";
    [ObservableProperty] private string _previewText = string.Empty;
    [ObservableProperty] private string _languageBadge = "AUTO";
    [ObservableProperty] private double _audioLevel;
    [ObservableProperty] private bool _isListening;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isRightToLeft;
    [ObservableProperty] private string _elapsedText = "00:00";

    public void Update(
        DictationState state,
        string committed,
        string partial,
        string languageCode,
        bool showPartial,
        bool isRtl,
        TimeSpan elapsed)
    {
        State = state;
        IsListening = state == DictationState.Listening;
        IsBusy = state is DictationState.Finalizing or DictationState.LoadingModel;
        IsRightToLeft = isRtl;
        LanguageBadge = string.IsNullOrWhiteSpace(languageCode) ? "AUTO" : languageCode.ToUpperInvariant();
        ElapsedText = $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";

        StatusLabel = state switch
        {
            DictationState.Listening => "Listening",
            DictationState.Finalizing => "Finalizing…",
            DictationState.LoadingModel => "Loading model…",
            DictationState.Error => "Error",
            _ => "Ready"
        };

        if (!showPartial)
        {
            PreviewText = state == DictationState.Listening ? "Speak now — press Esc to cancel" : StatusLabel;
            return;
        }

        var combined = string.IsNullOrWhiteSpace(partial) ? committed : (string.IsNullOrWhiteSpace(committed) ? partial : $"{committed} {partial}");
        if (string.IsNullOrWhiteSpace(combined))
        {
            PreviewText = state == DictationState.Listening ? "Speak now…" : StatusLabel;
        }
        else
        {
            // Keep the tail of long text visible in the compact floating pill
            PreviewText = combined.Length > 140 ? "…" + combined[^139..] : combined;
        }
    }
}
