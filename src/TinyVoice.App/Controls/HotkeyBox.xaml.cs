using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TinyVoice.Windows;

namespace TinyVoice.App.Controls;

public partial class HotkeyBox : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty HotkeyProperty =
        DependencyProperty.Register(nameof(Hotkey), typeof(string), typeof(HotkeyBox),
            new FrameworkPropertyMetadata("Ctrl+Alt+Space", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnHotkeyChanged));

    private bool _recording;

    public string Hotkey
    {
        get => (string)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    public event EventHandler<string>? HotkeyRecorded;

    public HotkeyBox()
    {
        InitializeComponent();
        MouseLeftButtonDown += (_, e) => { e.Handled = true; BeginRecording(); };
        LostKeyboardFocus += (_, _) => EndRecording();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private static void OnHotkeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyBox box && !box._recording)
        {
            box.DisplayTextBlock.Text = e.NewValue as string ?? string.Empty;
        }
    }

    private void BeginRecording()
    {
        _recording = true;
        Focus();
        DisplayTextBlock.Text = "Press shortcut…";
        HintTextBlock.Text = "Esc to cancel";
        BoxBorder.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "BgInputFocusBrush");
        AccentBottomLine.Height = 2;
        AccentBottomLine.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "AccentBrush");
    }

    private void EndRecording()
    {
        _recording = false;
        DisplayTextBlock.Text = Hotkey;
        HintTextBlock.Text = "Click to edit";
        BoxBorder.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "BgInputBrush");
        AccentBottomLine.Height = 1;
        AccentBottomLine.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "BorderInputBottomBrush");
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            EndRecording();
            return;
        }

        // Allow standalone RightAlt / RightCtrl / RightShift for ergonomic push-to-talk
        var vk = (ushort)KeyInterop.VirtualKeyFromKey(key);
        if (key is Key.RightAlt or Key.RightCtrl or Key.RightShift)
        {
            var solo = HotkeyGesture.FormatVirtualKey(vk);
            Commit(solo);
            return;
        }

        // Wait until user presses a non-modifier key for combinations
        if (key is Key.LeftCtrl or Key.LeftAlt or Key.LeftShift or Key.LWin or Key.RWin)
        {
            return;
        }

        var mods = Keyboard.Modifiers;
        var ctrl = (mods & ModifierKeys.Control) != 0;
        var alt = (mods & ModifierKeys.Alt) != 0;
        var shift = (mods & ModifierKeys.Shift) != 0;
        var win = (mods & ModifierKeys.Windows) != 0;

        var formatted = HotkeyGesture.Format(ctrl, alt, shift, win, vk);
        if (HotkeyGesture.TryParse(formatted, out var parsed, out _) && parsed is not null)
        {
            Commit(parsed.DisplayText);
        }
    }

    private void Commit(string gesture)
    {
        Hotkey = gesture;
        EndRecording();
        HotkeyRecorded?.Invoke(this, gesture);
    }
}
