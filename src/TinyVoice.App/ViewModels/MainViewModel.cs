using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;

namespace TinyVoice.App.ViewModels;

public enum NavPage
{
    Dictate,
    Models,
    History,
    Settings,
    About
}

public sealed partial class MainViewModel : ObservableObject
{
    public DictateViewModel Dictate { get; }
    public ModelsViewModel Models { get; }
    public HistoryViewModel History { get; }
    public SettingsViewModel Settings { get; }
    public AboutViewModel About { get; }
    public OverlayViewModel Overlay { get; }

    public string AppVersionDisplay => AppVersionInfo.Display;

    [ObservableProperty] private NavPage _currentPage = NavPage.Dictate;
    [ObservableProperty] private object _currentViewModel;
    [ObservableProperty] private bool _isDictateSelected = true;
    [ObservableProperty] private bool _isModelsSelected;
    [ObservableProperty] private bool _isHistorySelected;
    [ObservableProperty] private bool _isSettingsSelected;
    [ObservableProperty] private bool _isAboutSelected;
    [ObservableProperty] private string _sidebarStatusText = "Starting…";
    [ObservableProperty] private DictationState _sidebarState = DictationState.NoModel;

    public MainViewModel(
        DictateViewModel dictate,
        ModelsViewModel models,
        HistoryViewModel history,
        SettingsViewModel settings,
        AboutViewModel about,
        OverlayViewModel overlay)
    {
        Dictate = dictate;
        Models = models;
        History = history;
        Settings = settings;
        About = about;
        Overlay = overlay;
        _currentViewModel = dictate;

        Dictate.NavigateToModelsAction = () => Navigate(NavPage.Models);
    }

    [RelayCommand]
    public void Navigate(NavPage page)
    {
        CurrentPage = page;
        CurrentViewModel = page switch
        {
            NavPage.Models => Models,
            NavPage.History => History,
            NavPage.Settings => Settings,
            NavPage.About => About,
            _ => Dictate
        };

        IsDictateSelected = page == NavPage.Dictate;
        IsModelsSelected = page == NavPage.Models;
        IsHistorySelected = page == NavPage.History;
        IsSettingsSelected = page == NavPage.Settings;
        IsAboutSelected = page == NavPage.About;

        if (page == NavPage.Models) Models.RebuildCatalog();
        else if (page == NavPage.History) History.Reload();
        else if (page == NavPage.Settings) Settings.UpdateHotkeyStatus();
        else if (page == NavPage.Dictate) { Dictate.RefreshModelsAndLanguages(); Dictate.RefreshMicrophones(); }
    }
}
