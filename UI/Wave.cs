using System.Windows.Input;

namespace MusHotbar;

internal sealed class Wave : FrameworkElement
{
    public readonly float[] Bars = new float[Spectrum.Count];
    public bool Timeline { get; set; }
    public double Fraction { get; set; }
    public bool Dragging => IsMouseCaptured;
    public bool CanSeek { get; set; }
    public event Action<double>? Seek;
    public event Action? Preview;
    public Brush Rail { get; set; } = Brushes.Transparent;
    public Brush Thumb { get; set; } = Brushes.Transparent;
    public Brush Accent { get; set; } = Brushes.Transparent;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 12 || h < 4) return;
        if (Timeline) dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        int n = Timeline ? Math.Max(12, (int)(w / 3.5)) : Bars.Length * 2 - 1;
        double step = (w - 8) / (n - 1), width = Math.Min(step * .68, 2.9);
        double x = 4 + (w - 8) * Fraction;
        // All bars share one gradient across the entire control.
        var fill = Accent;
        if (Accent is LinearGradientBrush gradient)
        {
            fill = new LinearGradientBrush
            {
                GradientStops = gradient.GradientStops,
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(3, 0),
                EndPoint = new Point(Timeline ? Math.Max(12, x) : w - 3, 0)
            };
        }
        for (int i = 0; i < n; i++)
        {
            int k = Math.Abs(i - n / 2);
            double center = 4 + i * step;
            double level = Timeline
                ? .14 + .61 * Math.Exp(-Math.Pow((center - x) / Math.Max(12, w * .145), 2)) * (.7 + .3 * Math.Pow(Math.Cos(i * 1.35), 2))
                : Bars[k] * (1.1 - .065 * k);
            double height = Math.Min(h, 2.2 + (h - 2.2) * level);
            dc.DrawRoundedRectangle(Timeline && center > x ? Rail : fill, null,
                new Rect(center - width / 2, (h - height) / 2, width, height), width / 2, width / 2);
        }
        if (Timeline && CanSeek)
        {
            double r = Dragging || IsMouseOver ? 4.5 : 3.5;
            dc.DrawEllipse(Rail, null, new Point(x, h / 2), r + 2.5, r + 2.5);
            dc.DrawEllipse(Thumb, null, new Point(x, h / 2), r, r);
        }
    }

    void Move(MouseEventArgs e)
    {
        Fraction = Math.Clamp((e.GetPosition(this).X - 4) / Math.Max(1, ActualWidth - 8), 0, 1);
        InvalidateVisual();
        Preview?.Invoke();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!Timeline) return;
        e.Handled = true;
        if (CanSeek && CaptureMouse()) Move(e);
    }
    protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) Move(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!Dragging) return;
        e.Handled = true;
        Move(e);
        ReleaseMouseCapture();
        Seek?.Invoke(Fraction);
    }
    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
}
