using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using TinyVoice.App.Services;

namespace TinyVoice.App;

public partial class MainWindow : Window
{
    private const int WmNcHitTest = 0x0084;
    private const int HtMaxButton = 9;

    private static readonly Duration TransitionDuration = new(TimeSpan.FromMilliseconds(150));

    private long _cachedHandle;
    private bool _isDark = true;
    private bool _micaActive;
    private HwndSource? _hwndSource;
    private object? _lastPageContent;

    public bool AllowActualClose { get; set; }
    public Func<bool>? ShouldMinimizeToTray { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        StateChanged += OnWindowStateChanged;
        Closed += OnWindowClosed;

        // Observe page content changes for a subtle Fluent entrance transition.
        var dpd = DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.ContentControl.ContentProperty, typeof(System.Windows.Controls.ContentControl));
        dpd?.AddValueChanged(PageHost, OnPageContentChanged);
    }

    /// <summary>
    /// Thread-safe cached Win32 HWND that can be read safely from background dictation threads.
    /// </summary>
    public nint GetHandle() => (nint)Volatile.Read(ref _cachedHandle);

    public void ApplyThemeVisuals(bool isDark)
    {
        _isDark = isDark;
        if (GetHandle() == nint.Zero)
        {
            return;
        }

        _micaActive = WindowBackdropHelper.Apply(this, isDark, enableMica: true);
        if (_micaActive)
        {
            ShellRoot.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "BgMicaTintBrush");
        }
        else
        {
            ShellRoot.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "BgSidebarBrush");
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        Volatile.Write(ref _cachedHandle, (long)handle);
        _hwndSource = HwndSource.FromHwnd(handle);
        _hwndSource?.AddHook(WndProc);
        ApplyThemeVisuals(_isDark);
        UpdateWindowChromeState();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateWindowChromeState();

    private void UpdateWindowChromeState()
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.Margin = new Thickness(7);
            RootBorder.BorderThickness = new Thickness(0);
            MaximizeGlyph.Text = "\uE923"; // Restore
            MaximizeButton.ToolTip = "Restore";
        }
        else
        {
            RootBorder.Margin = new Thickness(0);
            RootBorder.BorderThickness = new Thickness(1);
            MaximizeGlyph.Text = "\uE922"; // Maximize
            MaximizeButton.ToolTip = "Maximize";
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // Return HTMAXBUTTON over our custom Maximize button so Windows 11 Snap Layouts work natively.
        if (msg == WmNcHitTest && WindowBackdropHelper.IsWindows11 && MaximizeButton.IsLoaded)
        {
            var raw = lParam.ToInt64();
            var screenX = (short)(raw & 0xFFFF);
            var screenY = (short)((raw >> 16) & 0xFFFF);
            var localPoint = MaximizeButton.PointFromScreen(new System.Windows.Point(screenX, screenY));
            if (localPoint.X >= 0 && localPoint.X <= MaximizeButton.ActualWidth
                && localPoint.Y >= 0 && localPoint.Y <= MaximizeButton.ActualHeight)
            {
                handled = true;
                return HtMaxButton;
            }
        }
        return nint.Zero;
    }

    private void OnPageContentChanged(object? sender, EventArgs e)
    {
        var current = PageHost.Content;
        if (ReferenceEquals(current, _lastPageContent) || current is null || !IsLoaded)
        {
            _lastPageContent = current;
            return;
        }
        _lastPageContent = current;

        var fade = new DoubleAnimation(0.0, 1.0, TransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var slide = new DoubleAnimation(8.0, 0.0, TransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        PageHost.BeginAnimation(OpacityProperty, fade);
        PageSlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, slide);
    }

    private void OnMinimizeClicked(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClicked(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        Volatile.Write(ref _cachedHandle, 0);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowActualClose && (ShouldMinimizeToTray?.Invoke() ?? false))
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }
}
