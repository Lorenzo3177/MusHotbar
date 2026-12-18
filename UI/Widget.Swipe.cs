using System.Windows.Input;

namespace MusHotbar;

public partial class Widget
{
    const double SwipeDistance = 48;
    Point? swipeOrigin;
    bool dragged;
    double swipeOffset;
    bool manuallyHidden;
    internal event Action? ManualVisibilityChanged;
    internal bool ManuallyHidden
    {
        get => manuallyHidden;
        private set
        {
            if (manuallyHidden == value) return;
            manuallyHidden = value;
            ManualVisibilityChanged?.Invoke();
        }
    }

    void PillMoved(object sender, MouseEventArgs e)
    {
        if (swipeOrigin == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) CancelSwipe();
        else TrackSwipe(e.GetPosition(Scene));
    }

    void PillReleased(object sender, MouseButtonEventArgs e)
    {
        if (swipeOrigin == null) return;
        e.Handled = true;
        HandleRelease(e.GetPosition(Scene));
    }

    void PillLostCapture(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == Pill) CancelSwipe();
    }

    // Measure against the stationary scene, even after the pointer leaves the pill.
    internal void TrackSwipe(Point position)
    {
        if (swipeOrigin is not Point start) return;
        var delta = position - start;
        dragged |= Math.Abs(delta.X) > 6 || Math.Abs(delta.Y) > 6;
        if (!dragged) return;
        swipeOffset = Math.Abs(delta.X) > Math.Abs(delta.Y) * 1.4
            ? Math.Clamp(delta.X / SwipeDistance, -1.5, 1.5) : 0;
        DrawSwipe(0);
    }

    void DrawSwipe(double exit)
    {
        // Shrink the expanded card as it moves so its edge stays inside the window.
        double pull = Math.Abs(swipeOffset);
        double distance = (12 + 19 * (1 - OpenAmount)) * pull + 64 * exit;
        double scale = 1 - .075 * pull - .40 * exit;
        SwipeShift.X = Math.Sign(swipeOffset) * distance;
        SwipeScale.ScaleX = SwipeScale.ScaleY = scale;
        Pill.Opacity = (1 - .13 * pull) * (1 - exit);
    }

    void ResetSwipe(bool animate)
    {
        swipeOffset = 0;
        Animate(SwipeShift, TranslateTransform.XProperty, 0, animate);
        Animate(SwipeScale, ScaleTransform.ScaleXProperty, 1, animate);
        Animate(SwipeScale, ScaleTransform.ScaleYProperty, 1, animate);
        Animate(Pill, OpacityProperty, 1, animate);
    }

    void CancelSwipe()
    {
        if (swipeOrigin == null) return;
        swipeOrigin = null;
        if (Pill.IsMouseCaptured) Pill.ReleaseMouseCapture();
        ResetSwipe(false);
    }

    internal void HandleRelease(Point position)
    {
        if (swipeOrigin == null) return;
        TrackSwipe(position);
        swipeOrigin = null;
        if (Pill.IsMouseCaptured) Pill.ReleaseMouseCapture();
        if (!dragged)
        {
            Expand(!expanded);
            firstPressOnPill = true;
            return;
        }
        if (Math.Abs(swipeOffset) < 1)
        {
            ResetSwipe(SystemParameters.ClientAreaAnimation);
            return;
        }

        ManuallyHidden = hidden = true;
        pauseGrace.Stop();
        StopResize();
        // Keep the current frame for the slide, then restore in compact mode.
        expanded = false;
        Full.IsHitTestVisible = false;
        SyncSpotify();
        SetCapsuleVisible(false, true);
        ManageAudio();
    }

    internal bool RestoreCapsule()
    {
        if (!ManuallyHidden) return false;
        FinishMotion(false);
        ManuallyHidden = false;
        Position(false);
        // A paused track gets the same five seconds to resume as after collapse.
        if (!playing && shown != Track.Empty) pauseGrace.Start();
        UpdateCapsuleVisibility(handle != 0 && Dock.Fullscreen(handle, slot));
        return true;
    }
}
