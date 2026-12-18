using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace MusHotbar;

public partial class Widget : Window
{
    readonly Preferences prefs;
    readonly Spectrum audio = new();
    readonly Media media;
    readonly DispatcherTimer frame = new(), check = new() { Interval = TimeSpan.FromSeconds(2) };
    bool firstPressOnPill;
    internal event Action? SuspendRequested;
    internal event Action? SettingsRequested;
    internal Preferences Options => prefs;
    internal bool TimersActive => frame.IsEnabled || check.IsEnabled || pauseGrace.IsEnabled || moving || resizing;
    internal bool Capturing => audio.Capturing;
    IntPtr handle;
    bool expanded, closing, locating, hidden, refreshPending, capsule;
    Slot slot = new(0, 0, 500, 48, 1, false);
    long lastCheck;
    internal static readonly Geometry PauseShape = Geometry.Parse("M0,0 H4 V14 H0 Z M8,0 H12 V14 H8 Z");
    internal static readonly Geometry PlayShape = Geometry.Parse("M1,0 L13,7 L1,14 Z");

    public Widget() : this(null) { }
    internal Widget(Media? source, SpotifySession? client = null, Preferences? options = null)
    {
        prefs = options ?? Preferences.Load();
        InitializeComponent();
        spotify = client ?? new SpotifySession();
        spotify.Changed += SyncSpotify;
        media = source ?? new(Dispatcher);
        media.TrackChanged += () => ShowSong(media.Song);
        media.Changed += () => ShowPlayback(media.State);
        Progress.Preview += () => UpdateClock(media.State);
        Progress.Seek += async fraction => { await media.Send("seek", fraction); UpdateClock(media.State); };
        ShowSong(Track.Empty, false);
        ShowPlayback(new());
        if (prefs.Capsule) Position(false);
        frame.Tick += Tick;
        pauseGrace.Tick += PauseExpired;
        check.Tick += async (_, _) => await Refresh();
        Loaded += Start;
        Deactivated += (_, _) =>
        {
            CancelSwipe();
            firstPressOnPill = false;
            if (!closing && expanded && !Progress.Dragging) Expand(false);
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CancelSwipe(); Expand(false); } };
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("user32.dll", SetLastError = true)]
    static extern int SetWindowLongW(IntPtr hwnd, int index, int value);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // ShowInTaskbar hides the taskbar button. Alt+Tab uses the native window style.
        const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
        var hwnd = new WindowInteropHelper(this).Handle;
        int styles = GetWindowLongW(hwnd, GWL_EXSTYLE);
        if (styles == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            Log.Error(new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
            return;
        }
        int updated = (styles | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        if (SetWindowLongW(hwnd, GWL_EXSTYLE, updated) == 0 && Marshal.GetLastPInvokeError() != 0)
            Log.Error(new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()));
    }

    async void Start(object sender, RoutedEventArgs e)
    {
        handle = new WindowInteropHelper(this).Handle;
        BindSpotifyKey();
        Opacity = 0;
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        await Refresh();
        if (closing) return;
        check.Start();
        await media.Connect();
    }

    void DisplayChanged(object? s, EventArgs e) => Dispatcher.InvokeAsync(async () => await Refresh());
    void PowerChanged(object s, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        Dispatcher.InvokeAsync(async () => { audio.Dispose(); await media.Connect(); await Refresh(); });
    }

    async Task Refresh()
    {
        if (closing) return;
        if (locating) { refreshPending = true; return; }
        locating = true;
        try
        {
            int monitor = prefs.Monitor, offset = prefs.Offset;
            var next = prefs.Capsule ? Dock.LocateCapsule(monitor, prefs.CapsuleOffset)
                : await Task.Run(() => Dock.Locate(monitor, offset));
            if (closing || refreshPending) return;
            bool moved = next != slot;
            slot = next;
            bool fullscreen = Dock.Fullscreen(handle, slot);
            if (slot.Capsule)
            {
                UpdateCapsuleVisibility(fullscreen, moved);
                if (!hidden && !moved) Dock.SetWindowPos(handle, -1, 0, 0, 0, 0, 0x13);
            }
            else
            {
                bool hide = fullscreen || (prefs.HideIdle && media.Song == Track.Empty);
                if (hide && expanded) Expand(false, false);
                if (hidden != hide || moved || (!hide && Opacity == 0))
                {
                    hidden = hide;
                    Opacity = hide ? 0 : 1;
                    IsHitTestVisible = !hide;
                    Position(false);
                    ManageAudio();
                }
                else if (!hidden) Dock.SetWindowPos(handle, -1, 0, 0, 0, 0, 0x13);
            }
            if (!hidden && !expanded && !resizing && media.State.Playing && prefs.Visualizer) audio.Start();
        }
        catch (Exception ex) { Log.Error(ex); }
        finally
        {
            locating = false;
            if (refreshPending)
            {
                refreshPending = false;
                _ = Refresh();
            }
        }
    }

    static void Animate<T>(T element, DependencyProperty property, double to, bool animate) where T : DependencyObject, IAnimatable
    {
        var current = (double)element.GetValue(property);
        element.BeginAnimation(property, null);
        element.SetValue(property, to);
        if (!animate || current == to) return;
        var transition = new DoubleAnimation(current, to, TimeSpan.FromMilliseconds(225))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        element.BeginAnimation(property, transition);
    }

    internal void UpdateCorners()
    {
        double radius = capsule ? Math.Clamp(prefs.CapsuleRadius, 0, 20) * (1 + .5 * OpenAmount)
            : Math.Clamp(prefs.CornerRadius, 0, Pill.Height / 2);
        Pill.CornerRadius = new CornerRadius(radius);
        Cover.CornerRadius = new CornerRadius(Math.Min(capsule ? 8 + 4 * OpenAmount : 8, radius * .65));
    }

    void Position(bool animate)
    {
        if (capsule != prefs.Capsule) SetLayout(prefs.Capsule);
        if (capsule)
        {
            PositionCapsule(animate);
            return;
        }
        double extra = (Heart.Visibility == Visibility.Visible ? 32 : 0) + (DjLink.Visibility == Visibility.Visible ? 36 : 0);
        bool above = expanded && slot.Room < 354 + extra;
        double max = above ? 472 + extra : Math.Min(472 + extra, slot.Room);
        double height = slot.Thickness;
        Animate(Pill, HeightProperty, height, false);
        UpdateCorners();
        Cover.Width = Cover.Height = Math.Min(32, height - 8);
        double width = expanded ? max : Math.Min(prefs.Visualizer ? 286 : 222, slot.Room);
        Meter.Width = Math.Clamp((width - 145) * .55, 42, 66);
        Animate(Pill, WidthProperty, width, animate);
        Width = 480 + extra;
        Height = height + 4;
        if (handle == 0 || slot.Capsule) return;
        int y = above ? slot.Y - (int)((Height + 4) * slot.Scale) : slot.Y + (slot.Height - (int)(Height * slot.Scale)) / 2;
        if (above && y < Forms.Screen.FromPoint(new System.Drawing.Point(slot.X, slot.Y)).Bounds.Top)
            y = slot.Y + slot.Height + (int)(4 * slot.Scale);
        Dock.SetWindowPos(handle, -1, slot.X, y, (int)Math.Ceiling(Width * slot.Scale), (int)Math.Ceiling(Height * slot.Scale), 0x10);
    }

    internal void Expand(bool value, bool animate = true)
    {
        firstPressOnPill = false;
        animate &= SystemParameters.ClientAreaAnimation;
        if (capsule && prefs.Capsule && expanded != value)
        {
            pauseGrace.Stop();
            if (!value && (!playing || pauseRequested) && shown != Track.Empty)
                pauseGrace.Start();
        }
        expanded = value;
        SyncSpotify();
        if (!expanded && Progress.Dragging) Progress.ReleaseMouseCapture();
        if (expanded && handle != 0) Activate();
        Position(animate);
        if (capsule)
        {
            if (!resizing) ManageAudio();
            return;
        }
        var incoming = value ? Full : Small;
        var outgoing = value ? Small : Full;
        incoming.Visibility = Visibility.Visible;
        Full.IsHitTestVisible = value;
        Animate(incoming, OpacityProperty, 1, animate);
        // Fade the outgoing view early to avoid overlapping two lines of text.
        var oldOpacity = outgoing.Opacity;
        outgoing.BeginAnimation(OpacityProperty, null);
        outgoing.Opacity = 0;
        if (animate) outgoing.BeginAnimation(OpacityProperty, new DoubleAnimation(oldOpacity, 0,
            TimeSpan.FromMilliseconds(65))
        { FillBehavior = FillBehavior.Stop });
        // Start rendering before accessing the media session or audio device.
        if (!animate || handle == 0) ManageAudio();
        else Dispatcher.InvokeAsync(() =>
        {
            if (closing || expanded != value) return;
            if (expanded)
            {
                lastCheck = Environment.TickCount64;
                media.ReadState();
            }
            else ManageAudio();
        }, DispatcherPriority.Background);
    }

    void PillPressed(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject origin) return;
        e.Handled = HandlePress(origin, e.ClickCount, e.GetPosition(Scene));
        if (swipeOrigin != null && !Pill.CaptureMouse()) CancelSwipe();
    }

    internal bool HandlePress(DependencyObject origin, int clickCount, Point position = default)
    {
        if (closing) return false;
        // The layout can move a transport button underneath the second press.
        // WPF already checks the double-click time and distance for this window.
        if (clickCount == 2 && firstPressOnPill)
        {
            firstPressOnPill = false;
            if (!capsule) SuspendRequested?.Invoke();
            return true;
        }
        firstPressOnPill = false;
        for (var node = origin; node != null && node != Pill; node = VisualTreeHelper.GetParent(node))
            if (node is Button or Wave { Timeline: true }) return false;
        if (capsule)
        {
            if (hidden || moving) return false;
            ResetSwipe(false);
            swipeOrigin = position;
            dragged = false;
            return true;
        }
        Expand(!expanded);
        firstPressOnPill = clickCount == 1;
        return true;
    }
    async void Transport(object sender, RoutedEventArgs e)
    {
        var command = (string)((Button)sender).Tag;
        bool pausing = capsule && expanded && playing && command == "toggle";
        if (pausing) pauseRequested = true;
        try { await media.Send(command); }
        finally { if (pausing) pauseRequested = false; }
    }

    internal void ShowSong(Track song, bool animate = true)
    {
        shown = song;
        SyncSpotify();
        if (Progress.Dragging) Progress.ReleaseMouseCapture();
        ApplyTheme(song.Theme, animate);
        Cover.Background = song.Art != null ? new ImageBrush(song.Art) { Stretch = Stretch.UniformToFill } : (Brush)Resources["Over"];
        Note.Visibility = song.Art == null ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Text = song.Title;
        ArtistText.Text = song.Artist;
        ArtistText.Visibility = song.Artist.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateCompactTitle();
        if (handle != 0 && (prefs.Capsule || prefs.HideIdle)) _ = Refresh();
    }

    void ApplyTheme(Palette p, bool animate)
    {
        ColorAnimation Transition(Color old, Color next) =>
            new(old, next, TimeSpan.FromMilliseconds(320)) { FillBehavior = FillBehavior.Stop };
        SolidColorBrush Set(string key, Color color)
        {
            var b = new SolidColorBrush(color);
            if (animate) b.BeginAnimation(SolidColorBrush.ColorProperty, Transition(((SolidColorBrush)Resources[key]).Color, color));
            Resources[key] = b;
            return b;
        }
        LinearGradientBrush Gradient(string key, Color a, Color b)
        {
            var old = (LinearGradientBrush)Resources[key];
            var brush = new LinearGradientBrush(a, b, 0) { StartPoint = old.StartPoint, EndPoint = old.EndPoint };
            if (animate)
                for (int i = 0; i < 2; i++) brush.GradientStops[i].BeginAnimation(GradientStop.ColorProperty,
                    Transition(old.GradientStops[i].Color, brush.GradientStops[i].Color));
            Resources[key] = brush;
            return brush;
        }
        Progress.Thumb = Set("Ink", p.Text);
        Set("Muted", p.Secondary);
        Set("Over", p.Hover);
        Set("Down", p.Pressed);
        Set("Stroke", p.Edge);
        Progress.Rail = Set("Line", p.Rail);
        Gradient("Surface", p.Left, p.Right);
        Gradient("CapsuleSurface", p.CapsuleLeft, p.CapsuleRight);
        Progress.Accent = Meter.Accent = Gradient("Spectrum", p.Start, p.End);
        Glow.Color = p.Start;
        Meter.InvalidateVisual();
        Progress.InvalidateVisual();
    }

    internal void ShowPlayback(Playback state)
    {
        bool changed = playing != state.Playing;
        playing = state.Playing;
        if (changed && playing)
        {
            pauseGrace.Stop();
            pauseRequested = false;
        }
        if (changed && capsule) UpdateCapsuleVisibility(handle != 0 && Dock.Fullscreen(handle, slot));
        Prev.IsEnabled = state.Previous;
        Play.IsEnabled = state.Toggle;
        Next.IsEnabled = state.Next;
        PlayIcon.Data = state.Playing ? PauseShape : PlayShape;
        Play.ToolTip = state.Playing ? "Пауза" : "Воспроизвести";
        AutomationProperties.SetName(Play, (string)Play.ToolTip);
        Progress.CanSeek = state.Seek;
        Progress.Cursor = state.Seek ? Cursors.Hand : Cursors.Arrow;
        UpdateClock(state);
        ManageAudio();
    }
    void ManageAudio()
    {
        if (resizing && !hidden) return;
        bool listen = !hidden && !expanded && prefs.Visualizer && media.State.Playing;
        Meter.Visibility = prefs.Visualizer ? Visibility.Visible : Visibility.Collapsed;
        if (listen) audio.Start();
        else
        {
            audio.Dispose();
            Array.Clear(Meter.Bars);
            Meter.InvalidateVisual();
        }
        frame.Interval = TimeSpan.FromMilliseconds(listen ? 33 : 100);
        frame.IsEnabled = listen || expanded;
    }

    void Tick(object? sender, EventArgs args)
    {
        if (resizing) return;
        if (!expanded)
        {
            audio.Read(Meter.Bars);
            Meter.InvalidateVisual();
            return;
        }
        if (swipeOrigin == null && !Progress.Dragging && !Pill.IsMouseOver &&
            (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed))
        { Expand(false); return; }
        if (media.Connected && Environment.TickCount64 - lastCheck > 5000)
        {
            lastCheck = Environment.TickCount64;
            media.ReadState();
        }
        UpdateClock(media.State);
    }

    internal static string Time(double seconds)
    {
        var value = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return seconds < 3600 ? $"{value.Minutes}:{value.Seconds:00}" : $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}";
    }

    void UpdateClock(Playback state)
    {
        if (!Progress.Dragging) Progress.Fraction = state.Length > 0 ? state.Current / state.Length : 0;
        var seconds = Progress.Fraction * state.Length;
        Elapsed.Text = state.Length > 0 ? Time(seconds) : "–:––";
        Remaining.Text = state.Length > 0 ? "−" + Time(Math.Ceiling(state.Length - seconds)) : "–:––";
        Clock.Text = Elapsed.Text + " / " + (state.Length > 0 ? Time(state.Length) : "–:––");
        Progress.InvalidateVisual();
    }

    void OpenSettings(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CancelSwipe();
        firstPressOnPill = false;
        SettingsRequested?.Invoke();
    }

    internal void ApplyOptions()
    {
        prefs.Save();
        if (capsule != prefs.Capsule) Expand(false, false);
        else Position(false);
        ManageAudio();
        if (handle != 0) _ = Refresh();
    }
    protected override void OnClosed(EventArgs e)
    {
        closing = true;
        StopResize();
        ResetCapsuleMotion();
        StopSpotify();
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        frame.Stop();
        check.Stop();
        media.Dispose();
        audio.Dispose();
        base.OnClosed(e);
    }
}
