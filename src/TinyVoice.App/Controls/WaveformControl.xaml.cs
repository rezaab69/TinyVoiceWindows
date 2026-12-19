using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace TinyVoice.App.Controls;

public partial class WaveformControl : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty LevelProperty =
        DependencyProperty.Register(nameof(Level), typeof(double), typeof(WaveformControl), new PropertyMetadata(0.0));

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(WaveformControl),
            new PropertyMetadata(false, OnIsActiveChanged));

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(nameof(BarBrush), typeof(System.Windows.Media.Brush), typeof(WaveformControl),
            new PropertyMetadata(null, OnBarBrushChanged));

    private static readonly double[] Weights = [0.45, 0.72, 0.92, 1.0, 0.90, 0.68, 0.42];
    private readonly Border[] _bars;
    private readonly double[] _currentHeights = [5, 5, 5, 5, 5, 5, 5];
    private readonly DispatcherTimer _timer;
    private double _phase;

    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public System.Windows.Media.Brush? BarBrush
    {
        get => (System.Windows.Media.Brush?)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public WaveformControl()
    {
        InitializeComponent();
        _bars = [Bar0, Bar1, Bar2, Bar3, Bar4, Bar5, Bar6];
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _timer.Tick += OnTick;
        Loaded += (_, _) => { ApplyBrush(); if (IsActive) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private static void OnIsActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WaveformControl wc)
        {
            if ((bool)e.NewValue && wc.IsLoaded)
            {
                wc._timer.Start();
            }
            else
            {
                wc._timer.Stop();
                wc.ResetBars();
            }
        }
    }

    private static void OnBarBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WaveformControl wc) wc.ApplyBrush();
    }

    private void ApplyBrush()
    {
        if (BarBrush is null) return;
        foreach (var bar in _bars)
        {
            bar.Background = BarBrush;
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _phase += 0.34;
        var level = Math.Clamp(Level, 0.0, 1.0);
        var maxH = Math.Max(14.0, ActualHeight > 0 ? ActualHeight - 4.0 : 24.0);
        var minH = 4.5;

        for (var i = 0; i < _bars.Length; i++)
        {
            var wave = 0.5 + 0.5 * Math.Sin(_phase + i * 0.95);
            var target = minH + (maxH - minH) * Weights[i] * Math.Max(0.14 + 0.14 * wave, level * (0.58 + 0.42 * wave));
            _currentHeights[i] += (target - _currentHeights[i]) * 0.42;
            _bars[i].Height = _currentHeights[i];
        }
    }

    private void ResetBars()
    {
        for (var i = 0; i < _bars.Length; i++)
        {
            _currentHeights[i] = 4.5;
            _bars[i].Height = 4.5;
        }
    }
}
