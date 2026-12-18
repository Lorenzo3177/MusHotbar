using System.Diagnostics;

namespace MusHotbar;

public partial class Widget
{
    readonly DispatcherTimer pauseGrace = new() { Interval = TimeSpan.FromSeconds(5) };
    bool playing, pauseRequested, moving;
    double phase;
    long motionStamp;

    bool CapsuleShouldHide => shown == Track.Empty || (!playing && !expanded && !pauseGrace.IsEnabled);

    void PauseExpired(object? sender, EventArgs e)
    {
        pauseGrace.Stop();
        if (capsule && !expanded && !playing && !closing) UpdateCapsuleVisibility();
    }

    void UpdateCapsuleVisibility(bool fullscreen = false, bool moved = false)
    {
        if (ManuallyHidden) return;
        bool hide = fullscreen || CapsuleShouldHide;
        if (hide || moved) CancelSwipe();
        if (hide && expanded) Expand(false, false);
        if (fullscreen || shown == Track.Empty) pauseGrace.Stop();
        bool changed = hidden != hide;
        hidden = hide;
        if (moved) Position(false);
        if (changed || moved || (fullscreen && moving) || (!hide && Opacity == 0))
        {
            SetCapsuleVisible(!hide, changed && !fullscreen && !expanded);
            ManageAudio();
        }
    }

    void ResetCapsuleMotion()
    {
        CancelSwipe();
        ManuallyHidden = false;
        pauseGrace.Stop();
        pauseRequested = false;
        FinishMotion(true);
    }

    void FinishMotion(bool visible)
    {
        if (moving)
        {
            CompositionTarget.Rendering -= MoveDrop;
            Pill.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "CapsuleSurface");
            Pill.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "Stroke");
        }
        moving = false;
        phase = visible ? 1 : 0;
        Droplet.Visibility = Visibility.Collapsed;
        Droplet.Data = null;
        ResetSwipe(false);
        IsHitTestVisible = visible;
        Opacity = visible ? 1 : 0;
    }

    void SetCapsuleVisible(bool visible, bool animate)
    {
        if (!animate || !SystemParameters.ClientAreaAnimation || (!visible && Opacity == 0))
        {
            FinishMotion(visible);
            return;
        }

        // A quick pause/resume reverses the same trajectory from the current frame.
        if (moving) return;
        moving = true;
        motionStamp = Stopwatch.GetTimestamp();
        IsHitTestVisible = false;
        Opacity = 1;
        if (ManuallyHidden)
        {
            CompositionTarget.Rendering += MoveDrop;
            return;
        }
        ResetSwipe(false);
        // Keep one continuous outline as the content fades in over the stretching drop.
        Pill.Background = null;
        Pill.BorderBrush = null;
        Droplet.Visibility = Visibility.Visible;
        DrawDrop(phase);
        CompositionTarget.Rendering += MoveDrop;
    }

    void MoveDrop(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double ms = Stopwatch.GetElapsedTime(motionStamp, now).TotalMilliseconds;
        motionStamp = now;
        if (ManuallyHidden)
        {
            phase = Math.Max(0, phase - ms / 190);
            if (phase == 0) FinishMotion(false);
            else DrawSwipe(Ease(1 - phase));
            return;
        }
        phase = Math.Clamp(phase + ms / (hidden ? -420 : 650), 0, 1);
        if (phase is 0 or 1) FinishMotion(!hidden);
        else DrawDrop(phase);
    }

    static double Ease(double value)
    {
        double x = Math.Clamp(value, 0, 1);
        return x * x * (3 - 2 * x);
    }

    void DrawDrop(double t)
    {
        double x = Width / 2;
        double gap = Pill.Margin.Top;
        double fall = Ease(t / .49);
        double y = -15 + (gap + 38) * fall - 3 * Ease((t - .49) / .20);
        double size = 10 + 7 * fall;

        if (t < .45)
        {
            // The liquid neck narrows at the edge, then pulls into the falling bead.
            double detach = Ease((t - .24) / .21);
            double stem = (1 - detach) * (18 - 14 * Ease(t / .29));
            double tip = -3 + (y - size + 3) * detach;
            double shoulder = size * .5523;
            var shape = new StreamGeometry();
            using (var c = shape.Open())
            {
                c.BeginFigure(new Point(x - stem, tip), true, true);
                c.LineTo(new Point(x + stem, tip), true, false);
                double outer = x + stem + shoulder * detach;
                double neck = tip + Math.Max(0, y - tip) * .55 * (1 - detach);
                c.BezierTo(new(outer, neck), new(x + size, y - shoulder), new(x + size, y), true, false);
                c.BezierTo(new(x + size, y + shoulder), new(x + shoulder, y + size), new(x, y + size), true, false);
                c.BezierTo(new(x - shoulder, y + size), new(x - size, y + shoulder), new(x - size, y), true, false);
                c.BezierTo(new(x - size, y - shoulder), new(2 * x - outer, neck), new(x - stem, tip), true, false);
            }
            shape.Freeze();
            Droplet.Data = shape;
        }
        else
        {
            double spread = Ease((t - .45) / .36);
            double settle = Ease((t - .81) / .19);
            double half = size + (Pill.Width / 2 - size) * spread + 5 * (spread - settle);
            double height = size + (20 - size) * spread - 3 * Math.Sin(Math.PI * spread);
            double radius = height + (Pill.CornerRadius.TopLeft - height) * spread;
            Droplet.Data = new RectangleGeometry(new Rect(x - half + .5, y - height + .5, 2 * half - 1, 2 * height - 1),
                Math.Max(0, radius - .5), Math.Max(0, radius - .5));
        }
        Pill.Opacity = Ease((t - .74) / .23);
    }
}
