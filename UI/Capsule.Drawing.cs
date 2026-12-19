using System.Globalization;
using Avalonia.Media.TextFormatting;
using static MusHotbar.Paint;

namespace MusHotbar;

internal static class Paint
{
    internal static SolidColorBrush Ink(Color c) => new(c);
    internal static LinearGradientBrush Gradient(Color a, Color b) => new()
    {
        StartPoint = new(0, 0, RelativeUnit.Relative),
        EndPoint = new(1, .4, RelativeUnit.Relative),
        GradientStops = new() { new GradientStop(a, 0), new GradientStop(b, 1) }
    };

    internal static double Ease(double t)
    {
        double x = Math.Clamp(t, 0, 1);
        return x * x * (3 - 2 * x);
    }

    internal static void Wave(DrawingContext dc, Palette p, double x, double y, double width, double fraction, float[]? levels = null)
    {
        bool meter = levels != null;
        int n = meter ? levels!.Length * 2 - 1 : (int)(width / 3.5);
        var grad = Gradient(p.Start, p.End);
        grad.StartPoint = new(x, y, RelativeUnit.Absolute);
        grad.EndPoint = new(x + width, y, RelativeUnit.Absolute);
        var rail = Ink(p.Rail);
        for (int i = 0; i < n; i++)
        {
            double u = (double)i / (n - 1);
            int k = Math.Abs(i - n / 2);
            double volume = meter ? levels![k] * (1.1 - .065 * k) :
                .14 + .61 * Math.Exp(-Math.Pow((u - fraction) / .145, 2)) * (.7 + .3 * Math.Pow(Math.Cos(i * 1.35), 2));
            double h = 2 + Math.Min(24, 22 * volume);
            dc.DrawRectangle(meter || u <= fraction ? grad : rail, null,
                new Rect(x + width * u - 1, y - h / 2, meter ? 1.5 : 2.4, h), 1.2, 1.2);
        }
        if (!meter) dc.DrawEllipse(Ink(p.Text), null, new Point(x + width * fraction, y), 3.7, 3.7);
    }

    internal static void Text(DrawingContext dc, string text, double x, double y, double width, double size, Color color,
        bool bold = false, TextAlignment align = TextAlignment.Left)
    {
        if (width < 1) return;
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal);
        using var layout = new TextLayout(text, face, size, Ink(color), align, TextWrapping.NoWrap,
            TextTrimming.CharacterEllipsis, maxWidth: width, maxLines: 1);
        layout.Draw(dc, new Point(x, y - layout.Height / 2));
    }

    static readonly Geometry Prev = Geometry.Parse("M0,1 H2 V15 H0 Z M15,1 L3,8 L15,15 Z");
    static readonly Geometry Next = Geometry.Parse("M13,1 H15 V15 H13 Z M0,1 L12,8 L0,15 Z");
    static readonly Geometry Play = Geometry.Parse("M2,0 L15,8 L2,16 Z");
    static readonly Geometry Pause = Geometry.Parse("M1,0 H6 V16 H1 Z M10,0 H15 V16 H10 Z");
    internal static readonly Geometry Heart = Geometry.Parse("M10,18 L2,10 C-4,2 6,-2 10,4 C14,-2 24,2 18,10 Z");

    internal static void Transport(DrawingContext dc, Playback state, Palette p, double x, double y)
    {
        dc.DrawEllipse(Ink(p.Hover), null, new Point(x, y), 22, 22);
        void Icon(Geometry icon, bool enabled, int offset)
        {
            using var opacity = dc.PushOpacity(enabled ? 1 : .4);
            using var transform = dc.PushTransform(Matrix.CreateTranslation(x + offset - 8, y - 8));
            dc.DrawGeometry(offset == 0 ? Gradient(p.Start, p.End) : Ink(p.Text), null, icon);
        }
        Icon(Prev, state.Previous, -60);
        Icon(state.Playing ? Pause : Play, state.Toggle, 0);
        Icon(Next, state.Next, 60);
    }
}

internal sealed partial class Capsule
{
    long heartStart;
    Palette Colors()
    {
        double t = Ease((Now - colorStart) / 320d);
        var p = Song.Theme;
        if (t >= 1) return p;
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        Color Blend(Color a, Color b) => Color.FromArgb(Mix(a.A, b.A), Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
        return p with
        {
            Left = Blend(old.Left, p.Left),
            Right = Blend(old.Right, p.Right),
            Start = Blend(old.Start, p.Start),
            End = Blend(old.End, p.End),
            Edge = Blend(old.Edge, p.Edge)
        };
    }

    void Draw(DrawingContext dc)
    {
        var p = Colors();
        double a = Ease(amount);
        double width = Compact + (360 - Compact) * a, height = 40 + 126 * a;
        double radius = Options.Radius * (1 + .5 * a);
        double pull = Math.Abs(swipe), exit = Ease(dismiss);
        double shift = Math.Sign(swipe) * ((31 - 19 * a) * pull + 64 * exit);
        double scale = 1 - .075 * pull - .4 * exit;
        double x = Width / 2, y = Gap + height / 2;
        var rect = new Rect(x - width / 2, Gap, width, height);
        if (phase >= 1)
        {
            var clipped = new Rect(x + shift - width * scale / 2, y - height * scale / 2,
                width * scale, height * scale);
            app.Desktop.Shape(this, clipped, radius * scale);
        }
        var fill = Gradient(p.CapsuleLeft, p.CapsuleRight);
        var edge = new Pen(Ink(p.Edge), 1);
        if (phase < 1)
        {
            DrawDrop(dc, phase, fill, edge);
            if (phase < .74) return;
        }
        using var motion = dc.PushTransform(Matrix.CreateTranslation(-x, -y) * Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation(x + shift, y));
        using var opacity = dc.PushOpacity(Ease((phase - .74) / .23) * (1 - .13 * pull) * (1 - exit));
        if (phase >= 1) dc.DrawRectangle(fill, edge, rect, radius, radius);
        using var body = dc.PushClip(new RoundedRect(rect, radius));
        using var origin = dc.PushTransform(Matrix.CreateTranslation(rect.X, rect.Y));
        double size = 28 + 26 * a;
        var cover = new Rect(8 + 9 * a, 6 + 10 * a, size, size);
        using (dc.PushClip(new RoundedRect(cover, Math.Min(8 + 4 * a, radius * .65))))
        {
            if (Song.Art is { } art) dc.DrawImage(art, cover);
            else
            {
                dc.FillRectangle(Ink(p.Hover), cover);
                Text(dc, "♫", cover.X, cover.Center.Y, size, size * .6, p.Start, true, TextAlignment.Center);
            }
        }
        if (a < .26)
        {
            using var compact = dc.PushOpacity(1 - Ease(a / .26));
            Text(dc, Song.Title, 46, 20 + 15 * a, width - (Options.Visualizer ? 120 : 60), 13, p.Text, true);
            if (Options.Visualizer) Wave(dc, p, width - 56, 20 + 15 * a, 40, 1, bars);
        }
        if (a <= .26) return;
        using var header = dc.PushOpacity(Ease((a - .26) / .37));
        double cy = 43 - 21 * (1 - a);
        double max = width - (Song.IsSpotify ? current?.Dj == true ? 205 : 166 : 130);
        Text(dc, Song.Title, 84, cy - 10, max, 17, p.Text, true);
        Text(dc, Now < noticeUntil ? notice ?? "" : Song.Artist, 84, cy + 12, max, 13, p.Secondary);
        var line = new Pen(Ink(p.Secondary), 1.7);
        dc.DrawLine(line, new(width - 32, cy + 3), new(width - 26, cy - 3));
        dc.DrawLine(line, new(width - 26, cy - 3), new(width - 20, cy + 3));
        if (Song.IsSpotify)
        {
            if (current?.Dj == true) Text(dc, "DJ", width - 106, cy, 32, 14, p.Start, true);
            using var heart = dc.PushTransform(Matrix.CreateTranslation(width - 69, cy - 10));
            using var fade = dc.PushOpacity(saving ? .45 : .25 + .75 * Ease((Now - heartStart) / 280d));
            var color = Gradient(p.Start, p.End);
            dc.DrawGeometry(current?.Liked == true ? color : null, new Pen(color, 1.8), Paint.Heart);
        }
        if (a > .49)
        {
            using var timeline = dc.PushOpacity(Ease((a - .49) / .35));
            double ty = 90 - 64 * (1 - a);
            double progress = seeking ? seek : playback.Length > 0 ? Math.Clamp(playback.Current / playback.Length, 0, 1) : 0;
            Text(dc, Playback.Time(playback.Length * progress), 11, ty, 43, 11, p.Secondary, false, TextAlignment.Center);
            Text(dc, "−" + Playback.Time(playback.Length * (1 - progress)), 305, ty, 47, 11, p.Secondary, false, TextAlignment.Center);
            Wave(dc, p, 60, ty, 240, progress);
        }
        if (a > .76)
        {
            using var controls = dc.PushOpacity(Ease((a - .76) / .24));
            Transport(dc, playback, p, 180, 133 - 86 * (1 - a));
        }
    }

    void DrawDrop(DrawingContext dc, double t, IBrush brush, Pen border)
    {
        double x = Width / 2, gap = Gap;
        double fall = Ease(t / .49);
        double y = -15 + (gap + 38) * fall - 3 * Ease((t - .49) / .20);
        double size = 10 + 7 * fall;
        if (t < .45)
        {
            double detach = Ease((t - .24) / .21);
            double stem = (1 - detach) * (18 - 14 * Ease(t / .29));
            double tip = -3 + (y - size + 3) * detach;
            double shoulder = size * .5523;
            var shape = new StreamGeometry();
            // Sample the very same curves for X11's integer window region.
            var outline = new List<Point>(50) { new(x - stem, tip), new(x + stem, tip) };
            using (var c = shape.Open())
            {
                void Curve(Point b, Point d, Point end)
                {
                    c.CubicBezierTo(b, d, end);
                    var start = outline[^1];
                    for (int i = 1; i <= 12; i++)
                    {
                        double u = i / 12d, v = 1 - u;
                        double At(double p0, double p1, double p2, double p3) =>
                            v*v*v*p0 + 3*v*v*u*p1 + 3*v*u*u*p2 + u*u*u*p3;
                        outline.Add(new Point(At(start.X, b.X, d.X, end.X), At(start.Y, b.Y, d.Y, end.Y)));
                    }
                }
                c.BeginFigure(outline[0], true);
                c.LineTo(outline[1]);
                double outer = x + stem + shoulder * detach;
                double neck = tip + Math.Max(0, y - tip) * .55 * (1 - detach);
                Curve(new(outer, neck), new(x + size, y - shoulder), new(x + size, y));
                Curve(new(x + size, y + shoulder), new(x + shoulder, y + size), new(x, y + size));
                Curve(new(x - shoulder, y + size), new(x - size, y + shoulder), new(x - size, y));
                Curve(new(x - size, y - shoulder), new(2 * x - outer, neck), new(x - stem, tip));
                c.EndFigure(true);
            }
            app.Desktop.Drop(this, outline);
            dc.DrawGeometry(brush, border, shape);
        }
        else
        {
            double spread = Ease((t - .45) / .36), settle = Ease((t - .81) / .19);
            double half = size + (Compact / 2 - size) * spread + 5 * (spread - settle);
            double height = size + (20 - size) * spread - 3 * Math.Sin(Math.PI * spread);
            double r = height + (Options.Radius - height) * spread;
            var bounds = new Rect(x - half, y - height, 2 * half, 2 * height);
            app.Desktop.Shape(this, bounds, r);
            dc.DrawRectangle(brush, border, bounds, r, r);
        }
    }
}
