using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using TinyVoice.App.Services;
using TinyVoice.App.ViewModels;
using TinyVoice.App.Views;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;
using TinyVoice.Core.Services;
using TinyVoice.Engine.TinyAsr;
using TinyVoice.Windows;

namespace TinyVoice.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\TinyVoice.SingleInstance";
    private const string ActivateEventName = @"Local\TinyVoice.ActivateWindow";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateListenerCts;
    private ServiceProvider? _services;
    private MainWindow? _mainWindow;
    private OverlayWindow? _overlayWindow;
    private TrayIconService? _trayIcon;
    private DispatcherTimer? _elapsedTimer;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        // Enforce single running instance so global hotkeys never collide with ourselves.
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(ActivateEventName);
                existing.Set();
            }
            catch
            {
                // Ignore if event isn't ready
            }
            Shutdown();
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        StartActivateListener();

        var services = new ServiceCollection();
        ConfigureServices(services);
        _services = services.BuildServiceProvider();

        var coordinator = _services.GetRequiredService<DictationCoordinator>();
        var themeService = _services.GetRequiredService<ThemeService>();
        var hotkeyService = _services.GetRequiredService<IGlobalHotkeyService>();
        var mainVm = _services.GetRequiredService<MainViewModel>();
        var modelRepo = _services.GetRequiredService<IModelRepository>();

        themeService.ApplyTheme(coordinator.Settings.ThemeMode);

        _mainWindow = new MainWindow
        {
            DataContext = mainVm,
            ShouldMinimizeToTray = () => coordinator.Settings.MinimizeToTrayOnClose
        };
        _mainWindow.ApplyThemeVisuals(themeService.IsDarkTheme);
        themeService.ThemeChanged += (_, isDark) => Dispatcher.InvokeAsync(() => _mainWindow?.ApplyThemeVisuals(isDark));
        coordinator.OwnWindowHandleProvider = () => _mainWindow?.GetHandle() ?? nint.Zero;

        _overlayWindow = new OverlayWindow { DataContext = mainVm.Overlay };
        _overlayWindow.StopRequested += (_, _) => _ = coordinator.StopDictationAsync();
        _overlayWindow.CancelRequested += (_, _) => _ = coordinator.CancelDictationAsync();

        _trayIcon = new TrayIconService();
        WireTrayIcon(_trayIcon, coordinator, mainVm);

        _elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _elapsedTimer.Tick += (_, _) =>
        {
            mainVm.Dictate.SyncFromCoordinator();
            UpdateOverlay(coordinator, mainVm.Overlay);
        };

        // Subscribe coordinator events -> UI updates cleanly on Dispatcher
        coordinator.StateChanged += (_, _) => Dispatcher.InvokeAsync(() => HandleStateChanged(coordinator, mainVm, hotkeyService));
        coordinator.TranscriptChanged += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            mainVm.Dictate.SyncFromCoordinator();
            UpdateOverlay(coordinator, mainVm.Overlay);
        });
        coordinator.InputLevelChanged += (_, level) => Dispatcher.InvokeAsync(() =>
        {
            mainVm.Dictate.AudioLevel = level;
            mainVm.Overlay.AudioLevel = level;
        });
        coordinator.TextInjected += (_, res) => Dispatcher.InvokeAsync(() => mainVm.Dictate.UpdateInjectionFeedback(res));
        coordinator.HistoryEntryAdded += (_, entry) => Dispatcher.InvokeAsync(() => mainVm.History.NotifyEntryAdded(entry));
        modelRepo.CatalogChanged += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            mainVm.Models.RebuildCatalog();
            mainVm.Dictate.RefreshModelsAndLanguages();
            SyncTrayModels(modelRepo, coordinator);
        });

        // Wire global hotkey
        hotkeyService.HotkeyPressed += (_, _) =>
        {
            if (coordinator.Settings.HotkeyMode == HotkeyMode.PushToTalk)
            {
                _ = coordinator.StartDictationAsync();
            }
            else
            {
                _ = coordinator.ToggleDictationAsync();
            }
        };
        hotkeyService.HotkeyReleased += (_, _) =>
        {
            if (coordinator.Settings.HotkeyMode == HotkeyMode.PushToTalk)
            {
                _ = coordinator.StopDictationAsync();
            }
        };
        hotkeyService.EscapePressed += (_, _) => _ = coordinator.CancelDictationAsync();

        hotkeyService.Register(
            coordinator.Settings.Hotkey,
            coordinator.Settings.HotkeyMode,
            coordinator.Settings.AllowEscapeToCancel);
        mainVm.Settings.UpdateHotkeyStatus();
        mainVm.Settings.SettingsApplied = () =>
        {
            mainVm.Dictate.SyncFromCoordinator();
            _trayIcon?.UpdateState(coordinator.State, coordinator.StatusMessage, coordinator.Settings.EnableSoundCues);
        };

        var startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
                             || coordinator.Settings.StartMinimizedToTray;
        if (!startMinimized)
        {
            _mainWindow.Show();
        }
        else
        {
            _trayIcon.ShowBalloon("TinyVoice is running", $"Press {coordinator.Settings.Hotkey} in any app to dictate offline.");
        }

        // Load active TinyASR model asynchronously without blocking startup UI.
        await coordinator.InitializeAsync();
        SyncTrayModels(modelRepo, coordinator);
        mainVm.Dictate.RefreshModelsAndLanguages();
        mainVm.Dictate.SyncFromCoordinator();
        mainVm.Models.RebuildCatalog();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<ISettingsStore, SettingsStore>();
        services.AddSingleton<IHistoryStore, HistoryStore>();
        services.AddSingleton<IModelRepository, ModelRepository>();
        services.AddSingleton<ISpeechEngine, TinyAsrSpeechEngine>();
        services.AddSingleton<ILanguageDetector, TinyLidDetector>();
        services.AddSingleton<IAudioCaptureService, AudioCaptureService>();
        services.AddSingleton<ITextInjector, TextInjector>();
        services.AddSingleton<IGlobalHotkeyService, GlobalHotkeyService>();
        services.AddSingleton<IStartupService, WindowsStartupService>();
        services.AddSingleton<ISoundCueService, SoundCueService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<DictationCoordinator>();

        services.AddSingleton<OverlayViewModel>();
        services.AddSingleton<DictateViewModel>();
        services.AddSingleton<ModelsViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<AboutViewModel>();
        services.AddSingleton<MainViewModel>();
    }

    private void WireTrayIcon(TrayIconService tray, DictationCoordinator coordinator, MainViewModel mainVm)
    {
        tray.ToggleDictationRequested += (_, _) => _ = coordinator.ToggleDictationAsync();
        tray.OpenMainWindowRequested += (_, _) => RestoreMainWindow();
        tray.OpenModelsRequested += (_, _) =>
        {
            RestoreMainWindow();
            mainVm.Navigate(NavPage.Models);
        };
        tray.SwitchModelRequested += (_, modelId) => _ = coordinator.LoadModelAsync(modelId);
        tray.ToggleSoundCuesRequested += (_, _) =>
        {
            var s = coordinator.Settings.Clone();
            s.EnableSoundCues = !s.EnableSoundCues;
            coordinator.UpdateSettings(s);
            mainVm.Settings.LoadFromSettings();
            tray.UpdateState(coordinator.State, coordinator.StatusMessage, s.EnableSoundCues);
        };
        tray.ExitRequested += (_, _) => ExitApplication();
    }

    private void HandleStateChanged(DictationCoordinator coordinator, MainViewModel mainVm, IGlobalHotkeyService hotkeyService)
    {
        if (hotkeyService is GlobalHotkeyService ghk)
        {
            ghk.SetEscapeActive(coordinator.State == DictationState.Listening);
        }

        mainVm.SidebarState = coordinator.State;
        mainVm.SidebarStatusText = coordinator.StatusMessage;
        mainVm.Dictate.SyncFromCoordinator();
        _trayIcon?.UpdateState(coordinator.State, coordinator.StatusMessage, coordinator.Settings.EnableSoundCues);

        if (_services is not null)
        {
            SyncTrayModels(_services.GetRequiredService<IModelRepository>(), coordinator);
        }

        if (coordinator.State == DictationState.Listening)
        {
            _elapsedTimer?.Start();
        }
        else
        {
            _elapsedTimer?.Stop();
        }

        UpdateOverlay(coordinator, mainVm.Overlay);
    }

    private void UpdateOverlay(DictationCoordinator coordinator, OverlayViewModel overlayVm)
    {
        if (_overlayWindow is null) return;

        var shouldShow = coordinator.Settings.ShowOverlay
                         && coordinator.State is DictationState.Listening or DictationState.Finalizing;

        overlayVm.Update(
            coordinator.State,
            coordinator.CommittedText,
            coordinator.PartialText,
            coordinator.CurrentLanguage,
            coordinator.Settings.ShowPartialTextInOverlay,
            coordinator.IsRightToLeft,
            coordinator.Elapsed);

        if (shouldShow)
        {
            _overlayWindow.Reposition(coordinator.Settings.OverlayPosition);
            if (!_overlayWindow.IsVisible)
            {
                _overlayWindow.Show();
                _overlayWindow.Reposition(coordinator.Settings.OverlayPosition);
            }
        }
        else if (_overlayWindow.IsVisible)
        {
            _overlayWindow.Hide();
        }
    }

    private void SyncTrayModels(IModelRepository repo, DictationCoordinator coordinator)
    {
        if (_trayIcon is null) return;
        var installed = repo.GetInstalledModels();
        var activeId = coordinator.LoadedModel?.ModelId;
        var items = repo.GetCatalog()
            .Where(e => e.Kind == ModelArtifactKind.SpeechModel && installed.ContainsKey(e.Id))
            .Select(e => (e.Id, e.DisplayName, string.Equals(e.Id, activeId, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        _trayIcon.UpdateInstalledModels(items);
    }

    private void RestoreMainWindow()
    {
        if (_mainWindow is null) return;
        if (!_mainWindow.IsVisible) _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized) _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private void StartActivateListener()
    {
        _activateListenerCts = new CancellationTokenSource();
        var token = _activateListenerCts.Token;
        _ = Task.Run(() =>
        {
            while (!token.IsCancellationRequested && _activateEvent is not null)
            {
                if (_activateEvent.WaitOne(500) && !token.IsCancellationRequested)
                {
                    Dispatcher.InvokeAsync(RestoreMainWindow);
                }
            }
        }, token);
    }

    private void ExitApplication()
    {
        if (_mainWindow is not null)
        {
            _mainWindow.AllowActualClose = true;
            _mainWindow.Close();
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _elapsedTimer?.Stop();
        _activateListenerCts?.Cancel();
        _activateEvent?.Dispose();
        _overlayWindow?.Close();
        _trayIcon?.Dispose();
        _services?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogException("Dispatcher", e.Exception);
        System.Windows.MessageBox.Show(
            $"TinyVoice encountered an unexpected error:\n\n{e.Exception.Message}\n\nDetails were saved to {AppPaths.LogsDirectory}.",
            "TinyVoice Error",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogException("AppDomain", ex);
        }
    }

    private static void LogException(string source, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            var logPath = Path.Combine(AppPaths.LogsDirectory, "error.log");
            File.AppendAllText(logPath, $"[{DateTimeOffset.UtcNow:O}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Never throw inside error logger
        }
    }
}
