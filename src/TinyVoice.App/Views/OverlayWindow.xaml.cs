using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using TinyVoice.Core.Models;

namespace TinyVoice.App.Views;

/// <summary>
/// Non-activating, always-on-top floating dictation HUD pill.
/// Uses WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW so it never steals focus from target apps.
/// </summary>
public partial class OverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    public event EventHandler? StopRequested;
    public event EventHandler? CancelRequested;

    public OverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExToolWindow | WsExNoActivate);
    }

    public void Reposition(OverlayPosition position)
    {
        var workArea = SystemParameters.WorkArea;
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : 84;
        const double margin = 18;

        switch (position)
        {
            case OverlayPosition.TopCenter:
                Left = workArea.Left + (workArea.Width - width) / 2.0;
                Top = workArea.Top + margin;
                break;
            case OverlayPosition.TopRight:
                Left = workArea.Right - width - margin;
                Top = workArea.Top + margin;
                break;
            case OverlayPosition.BottomRight:
                Left = workArea.Right - width - margin;
                Top = workArea.Bottom - height - margin;
                break;
            default: // BottomCenter
                Left = workArea.Left + (workArea.Width - width) / 2.0;
                Top = workArea.Bottom - height - margin;
                break;
        }
    }

    private void OnStopClicked(object sender, RoutedEventArgs e) => StopRequested?.Invoke(this, EventArgs.Empty);
    private void OnCancelClicked(object sender, RoutedEventArgs e) => CancelRequested?.Invoke(this, EventArgs.Empty);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);
}
