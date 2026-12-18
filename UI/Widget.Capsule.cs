using System.Windows.Automation;
using System.Windows.Media.Animation;
using System.Windows.Controls;

namespace MusHotbar;

public partial class Widget
{
    void UpdateCompactTitle()
    {
        string label = shown == Track.Empty ? "Музыка не играет" :
            shown.Title + (shown.Artist.Length > 0 ? "  ·  " + shown.Artist : "");
        OneLine.Text = capsule && shown != Track.Empty ? shown.Title : label;
        AutomationProperties.SetName(Pill, label);
    }

    void SetLayout(bool island)
    {
        StopResize();
        ResetCapsuleMotion();
        Pill.BeginAnimation(WidthProperty, null);
        Small.BeginAnimation(OpacityProperty, null);
        Full.BeginAnimation(OpacityProperty, null);
        Small.VerticalAlignment = island ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        Small.Height = island ? 38 : double.NaN;
        CompactShift.Y = 0;
        Pill.Margin = new Thickness(0);
        capsule = island;
        if (island && handle != 0)
        {
            hidden = true;
            FinishMotion(false);
        }
        // Move the existing controls only on a mode switch. Both views keep the
        // same media state, seek capture, Spotify actions and event handlers.
        void Move(Decorator bar, Decorator top)
        {
            var (from, to) = island ? (bar, top) : (top, bar);
            var child = from.Child;
            from.Child = null;
            to.Child = child;
        }
        Move(BarInfo, CapsuleInfo);
        Move(BarSeek, CapsuleSeek);
        Move(BarControls, CapsuleControls);
        Move(BarExtras, CapsuleExtras);
        CapsuleBody.Visibility = island ? Visibility.Visible : Visibility.Collapsed;
        BarBody.Visibility = Halo.Visibility = island ? Visibility.Collapsed : Visibility.Visible;
        Pill.HorizontalAlignment = island ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Pill.VerticalAlignment = island ? VerticalAlignment.Top : VerticalAlignment.Center;
        Pill.SetResourceReference(Border.BackgroundProperty, island ? "CapsuleSurface" : "Surface");
        Grid.SetColumn(Full, island ? 0 : 1);
        Grid.SetColumnSpan(Full, island ? 2 : 1);
        Full.Margin = island ? new Thickness(0) : new Thickness(10, 0, 0, 0);
        Full.VerticalAlignment = island ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        Full.Height = island ? 164 : double.NaN;
        TitleText.FontSize = island ? 17 : 13;
        ArtistText.FontSize = island ? 13 : 11;
        ArtistText.Margin = new Thickness(0, island ? 3 : 0, 0, 0);
        foreach (var button in new[] { Prev, Play, Next })
        {
            button.Width = island ? 44 : 32;
            button.Height = island ? 44 : 30;
            var icon = (FrameworkElement)button.Content;
            icon.RenderTransformOrigin = new Point(.5, .5);
            icon.RenderTransform = island ? new ScaleTransform(1.24, 1.24) : Transform.Identity;
        }
        Play.Margin = new Thickness(island ? 16 : 0, 0, island ? 16 : 0, 0);
        Play.SetResourceReference(BackgroundProperty, island ? "Over" : "NoFill");
        PlayIcon.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, island ? "Spectrum" : "Ink");
        Cover.VerticalAlignment = island ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (!island)
        {
            Cover.BeginAnimation(WidthProperty, null);
            Cover.BeginAnimation(HeightProperty, null);
            Animate(CoverShift, TranslateTransform.XProperty, 0, false);
            Animate(CoverShift, TranslateTransform.YProperty, 0, false);
        }
        UpdateCompactTitle();
    }

    void PositionCapsule(bool animate)
    {
        // Only move the native window when the display or top offset changes.
        Width = slot.Capsule ? slot.Width / slot.Scale : 360;
        // Include the gap above the resting capsule so the drop can reach the screen edge.
        double gap = slot.TopInset / slot.Scale;
        Pill.Margin = new Thickness(0, gap, 0, 0);
        Height = 166 + gap;
        Meter.Width = 48;
        Full.Visibility = Visibility.Visible;
        Full.IsHitTestVisible = expanded;
        double target = expanded ? 1 : 0;
        StopResize();
        if (animate && target != OpenAmount)
        {
            resizeStart = OpenAmount;
            resizeStamp = null;
            resizing = true;
            CompositionTarget.Rendering += ResizeFrame;
        }
        else ApplyExpansion(target);
        if (!animate && handle != 0 && slot.Capsule)
            Dock.SetWindowPos(handle, -1, slot.X, slot.Y - slot.TopInset, slot.Width, slot.Height + slot.TopInset, 0x10);
    }

    readonly KeySpline resizeCurve = new(.25, .08, .22, 1);
    bool resizing;
    double resizeStart;
    double OpenAmount { get; set; }
    TimeSpan? resizeStamp;

    void StopResize()
    {
        if (resizing) CompositionTarget.Rendering -= ResizeFrame;
        resizing = false;
    }

    void ResizeFrame(object? sender, EventArgs args)
    {
        var now = ((RenderingEventArgs)args).RenderingTime;
        resizeStamp ??= now;
        double target = expanded ? 1 : 0;
        double duration = (expanded ? 360 : 300) * Math.Sqrt(Math.Abs(target - resizeStart));
        double t = Math.Clamp((now - resizeStamp.Value).TotalMilliseconds / duration, 0, 1);
        if (t < 1)
        {
            ApplyExpansion(resizeStart + (target - resizeStart) * resizeCurve.GetSplineProgress(t));
            return;
        }
        StopResize();
        ApplyExpansion(target);
        // WASAPI teardown and media session reads can block the UI thread.
        Dispatcher.InvokeAsync(() =>
        {
            if (closing || resizing || !capsule) return;
            if (expanded && handle != 0)
            {
                lastCheck = Environment.TickCount64;
                media.ReadState();
            }
            else ManageAudio();
        }, DispatcherPriority.Background);
    }

    void ApplyExpansion(double amount)
    {
        OpenAmount = amount;
        double compact = Math.Min(Width, prefs.Visualizer ? 218 : 176);
        Pill.Width = compact + (Width - compact) * amount;
        Pill.Height = 40 + 126 * amount;
        Cover.Width = Cover.Height = 28 + 26 * amount;
        CoverShift.X = 9 * amount;
        CoverShift.Y = 5 + 10 * amount;
        UpdateCorners();

        // Each layer follows the same progress in both directions. Keep text
        // mutually exclusive and reveal the buttons only once they fit.
        CompactShift.Y = 15 * amount;
        Small.Opacity = 1 - Ease(amount / .26);
        Full.Opacity = Ease((amount - .26) / .37);
        HeaderShift.Y = -21 * (1 - amount);
        TimelineShift.Y = -64 * (1 - amount);
        ControlsShift.Y = -86 * (1 - amount);
        CapsuleTimeline.Opacity = Ease((amount - .49) / .35);
        CapsuleControls.Opacity = Ease((amount - .76) / .24);
        CapsuleHeader.IsHitTestVisible = amount > .45;
        CapsuleControls.IsHitTestVisible = amount > .80;
        CapsuleTimeline.IsHitTestVisible = amount > .60;
    }
}
