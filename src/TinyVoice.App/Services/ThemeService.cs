using Microsoft.Win32;
using System.Windows;
using TinyVoice.Core.Models;

namespace TinyVoice.App.Services;

/// <summary>
/// Manages runtime Light / Dark / System theme switching without restarting the app.
/// Automatically tracks Windows theme changes when <see cref="AppThemeMode.System"/> is selected.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string LightUri = "pack://application:,,,/TinyVoice.App;component/Themes/LightTheme.xaml";
    private const string DarkUri = "pack://application:,,,/TinyVoice.App;component/Themes/DarkTheme.xaml";

    private bool _subscribed;
    private bool _disposed;

    public AppThemeMode CurrentMode { get; private set; } = AppThemeMode.Dark;
    public bool IsDarkTheme { get; private set; } = true;

    public event EventHandler<bool>? ThemeChanged;

    public void ApplyTheme(AppThemeMode mode)
    {
        CurrentMode = mode;
        var resolvedDark = ResolveDark(mode);
        IsDarkTheme = resolvedDark;

        EnsureSystemPreferenceSubscription(mode == AppThemeMode.System);
        SwapPaletteDictionary(resolvedDark);
        ThemeChanged?.Invoke(this, resolvedDark);
    }

    private void EnsureSystemPreferenceSubscription(bool shouldSubscribe)
    {
        if (shouldSubscribe && !_subscribed)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _subscribed = true;
        }
        else if (!shouldSubscribe && _subscribed)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _subscribed = false;
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (CurrentMode != AppThemeMode.System || e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        var app = System.Windows.Application.Current;
        if (app is null) return;

        app.Dispatcher.InvokeAsync(() =>
        {
            var resolvedDark = IsWindowsDarkTheme();
            if (resolvedDark == IsDarkTheme) return;
            IsDarkTheme = resolvedDark;
            SwapPaletteDictionary(resolvedDark);
            ThemeChanged?.Invoke(this, resolvedDark);
        });
    }

    private static void SwapPaletteDictionary(bool resolvedDark)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        var targetSource = new Uri(resolvedDark ? DarkUri : LightUri, UriKind.Absolute);
        var dictionaries = app.Resources.MergedDictionaries;

        var existing = dictionaries.FirstOrDefault(d =>
            d.Source is not null &&
            (d.Source.OriginalString.Contains("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)
             || d.Source.OriginalString.Contains("LightTheme.xaml", StringComparison.OrdinalIgnoreCase)));

        var newDict = new ResourceDictionary { Source = targetSource };
        if (existing is not null)
        {
            var idx = dictionaries.IndexOf(existing);
            dictionaries[idx] = newDict;
        }
        else
        {
            dictionaries.Insert(0, newDict);
        }
    }

    private static bool ResolveDark(AppThemeMode mode) => mode switch
    {
        AppThemeMode.Dark => true,
        AppThemeMode.Light => false,
        _ => IsWindowsDarkTheme()
    };

    private static bool IsWindowsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            return val is int intVal ? intVal == 0 : true;
        }
        catch
        {
            return true;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        EnsureSystemPreferenceSubscription(false);
    }
}
