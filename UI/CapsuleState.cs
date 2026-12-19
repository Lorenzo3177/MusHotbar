namespace MusHotbar;

// All deadlines are monotonic. A manual dismissal survives a change of player.
internal sealed class CapsuleState
{
    internal bool Expanded { get; private set; }
    internal bool Manual { get; private set; }
    internal bool Playing { get; private set; }
    internal bool Available { get; private set; }
    internal bool Fullscreen, Suspended;
    long grace, pauseIntent;

    internal bool Visible(long now) => Available && !Suspended && !Fullscreen && !Manual &&
        (Playing || Expanded || now < grace);

    internal void Update(bool available, bool playing, long now)
    {
        if (!available) { Expanded = false; grace = pauseIntent = 0; }
        if (playing && !Playing) grace = pauseIntent = 0;
        if (!playing && Playing && !Expanded && now < pauseIntent)
            grace = Math.Max(grace, pauseIntent);
        Playing = playing;
        Available = available;
    }

    internal void PauseRequested(long now) => pauseIntent = now + 1500;
    internal void Toggle(long now)
    {
        Expanded = !Expanded;
        grace = !Expanded && (!Playing || now < pauseIntent) ? now + 5000 : 0;
    }

    internal void Collapse() { Expanded = false; grace = pauseIntent = 0; }
    internal void Dismiss() { Manual = true; Collapse(); }
    internal bool Restore(long now)
    {
        if (!Manual) return false;
        Manual = false;
        if (Available && !Playing) grace = now + 5000;
        return true;
    }
    internal static bool IsSwipe(double dx, double dy) => Math.Abs(dx) >= 48 && Math.Abs(dx) > Math.Abs(dy) * 1.4;
}
