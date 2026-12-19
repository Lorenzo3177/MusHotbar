using Avalonia.Input;
using Avalonia.Controls.ApplicationLifetimes;

namespace MusHotbar;

internal sealed partial class Capsule : Window
{
    readonly App app;
    readonly Surface surface;
    readonly Spectrum audio = new();
    readonly float[] bars = new float[Spectrum.Count];
    readonly DispatcherTimer timer = new();
    internal readonly CapsuleState State = new();
    internal Track Song { get; private set; } = Track.Empty;
    Snapshot? source;
    Playback playback = new();
    CancellationTokenSource? coverRequest, lookup;
    CurrentTrack? current;
    bool saving;
    long last, lastTap, colorStart;
    double phase, amount, swipe, dismiss;
    Palette old = Palette.Neutral;
    Point? press;
    bool dragged, seeking;
    string action = "";
    string? notice;
    long noticeUntil;
    double seek;
    Preferences Options => app.Options;
    double Gap => Options.Offset;
    double Compact => Options.Visualizer ? 218 : 176;
    static long Now => Environment.TickCount64;
    internal event Action? Changed;

    public Capsule(App app)
    {
        this.app = app;
        Title = "MusHotbar";
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        SystemDecorations = SystemDecorations.None;
        app.Desktop.Configure(this, capsule: true);
        CanResize = ShowActivated = false;
        Topmost = true;
        Width = 364;
        Height = Gap + 170;
        surface = new Surface(this) { Cursor = new Cursor(StandardCursorType.Hand) };
        Content = surface;
        timer.Tick += (_, _) => Frame();
        Deactivated += (_, _) => { if (State.Expanded && press == null) Toggle(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && State.Expanded) Toggle(); };
        surface.PointerPressed += Down;
        surface.PointerMoved += Move;
        surface.PointerReleased += Up;
        surface.PointerCaptureLost += (_, _) => CancelPress();
        app.Media.Changed += Update;
        app.Spotify.Changed += Inspect;
        app.Desktop.Fullscreen += full =>
        {
            State.Fullscreen = full;
            if (full) State.Collapse();
            Wake();
        };
        Closed += (_, _) => Stop();
    }

    internal void PositionOnScreen()
    {
        var screens = Screens.All;
        var screen = screens.ElementAtOrDefault(Options.Monitor) ?? Screens.Primary;
        if (screen == null) return;
        var area = screen.WorkingArea;
        int x = area.X + area.Width / 2;
        Height = Gap + 170;
        var position = new PixelPoint(x - (int)Math.Round(Width * screen.Scaling / 2), area.Y);
        if (Position != position) Position = position;
        app.Desktop.Send($"check {x} {area.Y + area.Height / 2}");
    }

    internal void Stop()
    {
        timer.Stop();
        audio.Dispose();
        coverRequest?.Cancel();
        lookup?.Cancel();
    }

    internal void Suspend(bool value)
    {
        State.Suspended = value;
        app.Media.Suspended = value;
        app.Desktop.Send(value ? "bind 0" : "bind 1");
        if (value)
        {
            State.Collapse();
            State.Restore(Now);
            Stop();
            Update(null);
        }
        else Wake();
    }

    internal async void Update(Snapshot? next)
    {
        var same = next != null && source != null &&
            (source.Bus, source.Id, source.Title, source.Artist, source.Cover) ==
            (next.Bus, next.Id, next.Title, next.Artist, next.Cover);
        source = next;
        playback = next?.State ?? new();
        State.Update(next != null, playback.Playing, Now);
        if (same) { Wake(); return; }
        coverRequest?.Cancel();
        coverRequest?.Dispose();
        coverRequest = new();
        var ct = coverRequest.Token;
        old = Song.Theme;
        var art = Song.Art;
        Song = next == null ? Track.Empty : new Track(next.Title, next.Artist, null, old,
            next.Bus.StartsWith("org.mpris.MediaPlayer2.spotify", StringComparison.OrdinalIgnoreCase));
        Changed?.Invoke();
        art?.Dispose();
        Inspect();
        Wake();
        if (next == null) return;
        var cover = await Covers.Load(next.Cover, ct);
        if (ct.IsCancellationRequested) { cover.Art?.Dispose(); return; }
        Song = Song with { Art = cover.Art, Theme = cover.Theme };
        colorStart = Now;
        Changed?.Invoke();
        Wake();
    }

    internal async void Inspect()
    {
        lookup?.Cancel();
        lookup?.Dispose();
        lookup = new();
        var token = lookup.Token;
        current = null;
        if (!Song.IsSpotify || !State.Expanded || !app.Spotify.Connected) return;
        try
        {
            var match = await app.Spotify.Inspect(Song, token);
            if (!token.IsCancellationRequested) current = match;
        }
        catch (Exception e) { if (!token.IsCancellationRequested) Log.Error(e); }
    }

    async void Favorite()
    {
        if (!app.Spotify.Connected) { app.OpenSpotify(); return; }
        if (saving || current?.Liked == true) return;
        saving = true;
        var song = Song;
        try
        {
            var match = current ?? await app.Spotify.Inspect(song, default);
            if (song != Song) return;
            if (match == null) throw new SpotifyError("В Spotify играет другой трек");
            if (!match.Liked) await app.Spotify.SaveTrack(match.Uri, default);
            if (song == Song) { current = match with { Liked = true }; heartStart = Now; }
        }
        catch (Exception e) { notice = SpotifySession.Explain(e); noticeUntil = Now + 3000; }
        finally { saving = false; Wake(); }
    }

    void Toggle()
    {
        State.Toggle(Now);
        if (State.Expanded) Activate();
        Inspect();
        Wake();
    }

    internal bool Restore()
    {
        if (!State.Restore(Now)) return false;
        dismiss = swipe = phase = amount = 0;
        Changed?.Invoke();
        Wake();
        return true;
    }

    void Down(object? sender, PointerPressedEventArgs e)
    {
        var p = e.GetPosition(surface);
        var button = e.GetCurrentPoint(surface).Properties;
        if (button.IsRightButtonPressed) { app.OpenSettings(); return; }
        if (!button.IsLeftButtonPressed || phase < 1 || State.Manual ||
            (e.ClickCount == 2 && Now - lastTap < 900)) return;
        press = p;
        dragged = false;
        action = Hit(p);
        seeking = action == "seek";
        if (seeking) seek = Math.Clamp((p.X - 62) / 240, 0, 1);
        e.Pointer.Capture(surface);
    }

    string Hit(Point p)
    {
        if (!State.Expanded || amount < .8) return "";
        double y = p.Y - Gap;
        if (y is >= 75 and <= 106 && p.X is >= 52 and <= 312) return "seek";
        if (y is >= 108 and <= 159)
        {
            if (Math.Abs(p.X - 122) <= 23) return "prev";
            if (Math.Abs(p.X - 182) <= 23) return "toggle";
            if (Math.Abs(p.X - 242) <= 23) return "next";
        }
        if (Song.IsSpotify && y is >= 18 and <= 64)
        {
            if (p.X is >= 284 and <= 322) return "heart";
            if (current?.Dj == true && p.X is >= 246 and < 284) return "dj";
        }
        return "";
    }

    void Move(object? sender, PointerEventArgs e)
    {
        if (press == null) return;
        var p = e.GetPosition(surface);
        var delta = p - press.Value;
        if (seeking) seek = Math.Clamp((p.X - 62) / 240, 0, 1);
        else if (action == "" && (dragged |= delta.X * delta.X + delta.Y * delta.Y > 36))
            swipe = Math.Abs(delta.X) > Math.Abs(delta.Y) * 1.4 ? Math.Clamp(delta.X / 48, -1.5, 1.5) : 0;
        Wake();
    }

    void CancelPress()
    {
        press = null;
        seeking = dragged = false;
        action = "";
    }

    void Up(object? sender, PointerReleasedEventArgs e)
    {
        if (press == null || e.InitialPressMouseButton != MouseButton.Left) return;
        Move(sender, e);
        var p = e.GetPosition(surface);
        var delta = p - press.Value;
        var cmd = action;
        bool moved = dragged;
        CancelPress();
        e.Pointer.Capture(null);
        if (cmd == "seek") { _ = app.Media.Send("seek", seek); Wake(); return; }
        if (cmd != "")
        {
            if (Hit(p) != cmd) return;
            if (cmd == "heart") Favorite();
            else if (cmd == "dj") { try { SpotifySession.OpenDj(); } catch (Exception ex) { Log.Error(ex); } }
            else
            {
                if (cmd == "toggle" && playback.Playing) State.PauseRequested(Now);
                _ = app.Media.Send(cmd);
            }
            return;
        }
        if (!moved) { lastTap = Now; Toggle(); return; }
        if (CapsuleState.IsSwipe(delta.X, delta.Y))
        {
            State.Dismiss();
            dismiss = .001;
            Inspect();
            Changed?.Invoke();
        }
        Wake();
    }

    internal void Wake()
    {
        if (!timer.IsEnabled) last = Now;
        Frame();
    }

    void Frame()
    {
        long now = Now;
        double dt = Math.Clamp(now - last, 0, 50);
        last = now;
        bool show = State.Visible(now);
        if (State.Suspended || State.Fullscreen || (State.Manual && dismiss == 0)) phase = 0;
        else if (dismiss > 0)
        {
            dismiss += dt / 190;
            if (dismiss >= 1) phase = 0;
        }
        else phase = Math.Clamp(phase + dt / (show ? 650 : -420), 0, 1);

        if (!show && phase <= 0)
        {
            if (IsVisible) Hide();
            CancelPress();
            amount = swipe = dismiss = 0;
            timer.Stop();
            audio.SetActive(false);
            return;
        }
        if (!IsVisible)
        {
            PositionOnScreen();
            app.Desktop.Shape(this, default, 0);
            Show();
            PositionOnScreen();
        }
        if (dismiss == 0)
        {
            if (press == null) swipe *= Math.Exp(-dt / 48);
            if (Math.Abs(swipe) < .002) swipe = 0;
            amount = Math.Clamp(amount + dt / (State.Expanded ? 360 : -300), 0, 1);
        }
        bool meter = Options.Visualizer && show && playback.Playing && amount == 0;
        audio.SetActive(meter);
        if (meter) audio.Read(bars); else Array.Clear(bars);
        bool changing = phase < 1 || !show || swipe != 0 || seeking || amount is > 0 and < 1 ||
            (State.Expanded != (amount == 1)) || now - colorStart < 350 || now - heartStart < 300;
        int delay = changing ? 16 : meter ? 33 : 160;
        timer.Interval = TimeSpan.FromMilliseconds(delay);
        if (!timer.IsEnabled) timer.Start();
        surface.InvalidateVisual();
    }

    sealed class Surface(Capsule window) : Control
    {
        public override void Render(DrawingContext context) => window.Draw(context);
    }
}
