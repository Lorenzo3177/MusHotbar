using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MusHotbar;
using Dock = MusHotbar.Dock;

internal static class CapsuleChecks
{
    [DllImport("user32.dll")]
    static extern int GetWindowLongW(IntPtr hwnd, int index);

    static bool IsToolWindow(Widget widget)
    {
        int styles = GetWindowLongW(new WindowInteropHelper(widget).EnsureHandle(), -20);
        const int toolWindow = 0x80, appWindow = 0x40000;
        return (styles & (toolWindow | appWindow)) == toolWindow;
    }

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    // Sample on the render thread's UI callback. A background timer can run
    // after the entire transition when WPF has several frames queued.
    static void WaitForExpansionFrame(Widget widget)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void Sample(object? sender, EventArgs e)
        {
            if (widget.Pill.Height >= 70) frame.Continue = false;
        }
        timeout.Tick += (_, _) => frame.Continue = false;
        CompositionTarget.Rendering += Sample;
        timeout.Start();
        try { System.Windows.Threading.Dispatcher.PushFrame(frame); }
        finally
        {
            timeout.Stop();
            CompositionTarget.Rendering -= Sample;
        }
    }

    static BitmapSource Snapshot(Widget widget)
    {
        var scene = widget.Scene;
        scene.Measure(new Size(widget.Width, widget.Height));
        scene.Arrange(new Rect(0, 0, widget.Width, widget.Height));
        scene.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)widget.Width * 2, (int)widget.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(scene);
        return bitmap;
    }

    internal static void Run(BitmapSource[] art, Action<bool, string> check)
    {
        var area = new System.Drawing.Rectangle(-2560, -180, 2560, 1400);
        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            var slot = Dock.CapsuleSlot(area, scale, 12);
            check(slot.X + slot.Width / 2 == -1280 && slot.Y == area.Top + 12 * scale, "capsule anchor");
            check(slot.Height == Math.Round(166 * scale) && slot.Capsule, "capsule DPI");
        }
        var actual = Dock.LocateCapsule(0, 12);
        check(actual.Capsule && actual.Room >= 359, "monitor DPI");
        var path = Path.GetTempFileName();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try
        {
            File.WriteAllText(path, "{\"CornerRadius\":11,\"Offset\":44}");
            var options = Preferences.Load(path);
            check(!options.Capsule && options.CapsuleOffset == 12, "migrate old settings");
            var widget = new Widget(null, new SpotifySession(new SpotifyChecks()), options);
            check(IsToolWindow(widget), "hotbar excluded from Alt+Tab before first show");
            TextOptions.SetTextFormattingMode(widget.Scene, TextFormattingMode.Ideal);
            var settings = new SettingsWindow(widget);
            var track = new Track("Sunset Drive", "FM-84", art[1], Palette.From(art[1]));
            widget.ShowSong(track, false);
            Click(settings.CapsuleMode);
            Click(settings.More);
            settings.Radius.Value = 18;
            var saved = Preferences.Load(path);
            check(saved.Capsule && saved.CapsuleOffset == 16 && saved.CapsuleRadius == 18, "saved top mode");
            check(saved.Offset == 44 && saved.CornerRadius == 11 && widget.Pill.CornerRadius.TopLeft == 18, "independent capsule settings");
            check(settings.OffsetLabel.Text == "Отступ сверху" && settings.Offset.Text == "16 px", "top mode controls");
            check(!settings.HideIdle.IsEnabled && settings.HideIdle.IsChecked == true && !saved.HideIdle, "capsule always hides on pause");
            settings.Radius.Value = 20;
            var state = new Playback(true, true, true, true, true, 0, 268, 84, Environment.TickCount64);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(32, 35, 44)), null, new Rect(0, 0, 396, 255));
                widget.ShowPlayback(state);
                for (int k = 0; k < widget.Meter.Bars.Length; k++)
                    widget.Meter.Bars[k] = (float)(.86 - .043 * k - .2 * Math.Sin(4 * k));
                widget.Meter.InvalidateVisual();
                dc.DrawImage(Snapshot(widget), new Rect(18, 16, 360, 166));
                Console.WriteLine($"DPI {actual.Scale}, layout {widget.Pill.Width}x{widget.Pill.Height} actual {widget.Pill.ActualWidth}x{widget.Pill.ActualHeight} in {widget.Scene.ActualWidth}x{widget.Scene.ActualHeight}");
                check(Math.Abs(widget.Pill.ActualWidth - 218) <= .51 && Math.Abs(widget.Pill.ActualHeight - 40) <= .51, "compact size");
                check((widget.Pill.TranslatePoint(new Point(109, 0), widget.Scene) - new Point(180, 0)).Length < 1, "centered at top");
                check(!widget.Pill.IsMouseCaptured && widget.OneLine.Text == track.Title, "compact title");
                widget.Expand(true, false);
                widget.ShowPlayback(state);
                dc.DrawImage(Snapshot(widget), new Rect(18, 72, 360, 166));
                check(Math.Abs(widget.Pill.ActualHeight - 166) <= .51 && Math.Abs(widget.Pill.ActualWidth - 360) <= .51, "expanded size");
                check(widget.CapsuleControls.IsAncestorOf(widget.Play) && widget.CapsuleSeek.IsAncestorOf(widget.Progress), "shared controls");
                check(widget.Progress.ActualWidth > 200 && widget.Progress.CanSeek && Math.Abs(widget.Play.ActualWidth - 44) <= .51, "seek and playback targets");
                check(widget.Elapsed.Text == "1:24" && widget.Remaining.Text.StartsWith("−3:0"), "time labels");
                check(!widget.HandlePress(widget.Progress, 1) && !widget.HandlePress(widget.PlayIcon, 1), "transport does not collapse");
            }
            var output = new RenderTargetBitmap(792, 510, 192, 192, PixelFormats.Pbgra32);
            output.Render(visual);
            Checks.Save(output, "dist/capsule.png");
            Click(settings.HotbarMode);
            widget.ShowPlayback(state with { Playing = false });
            check(settings.HideIdle.IsEnabled && settings.HideIdle.IsChecked == false && widget.Opacity == 1, "hotbar can remain visible when paused");
            widget.ShowPlayback(state);
            check(!options.Capsule && settings.Radius.Value == 11 && settings.Offset.Text == "44 px", "restore hotbar");
            widget.Expand(true, false);
            Snapshot(widget);
            check(widget.BarControls.IsAncestorOf(widget.Play) && widget.BarSeek.IsAncestorOf(widget.Progress) &&
                Math.Abs(widget.Pill.ActualHeight - 44) <= .51 && Math.Abs(widget.Pill.ActualWidth - 472) <= .51, "original hotbar layout");
            bool suspended = false;
            settings.SuspendRequested += () => suspended = true;
            widget.HandlePress(widget.Cover, 1);
            check(widget.HandlePress(widget.Cover, 2) && !widget.Full.IsHitTestVisible && !suspended,
                "hotbar double click collapses once without suspending");
            check(settings.HotbarHint.Visibility == Visibility.Visible, "hotbar controls hint");
            Click(settings.CapsuleMode);
            widget.ShowSong(track with { Title = "A very long song name with many additional words", IsSpotify = true }, false);
            widget.HandlePress(widget.OneLine, 1);
            check(!widget.Full.IsHitTestVisible, "holding the capsule does not expand it");
            widget.HandleRelease(new Point(2, 1));
            check(widget.Full.IsHitTestVisible && widget.CapsuleExtras.IsAncestorOf(widget.Heart), "immediate click, Spotify controls");
            check(widget.HandlePress(widget.Heart, 2), "second press cannot trigger a newly revealed button");
            check(!suspended && widget.Full.IsHitTestVisible && settings.HotbarHint.Visibility == Visibility.Collapsed, "capsule ignores double click");
            if (SystemParameters.ClientAreaAnimation)
            {
                WaitForExpansionFrame(widget);
                check(widget.Pill.Height is > 40 and < 166, $"intermediate expansion at {widget.Pill.Height}");
                check(widget.Pill.Width is > 218 and < 360, "capsule owns width after hotbar animation");
                check(widget.Full.Opacity == 0 || widget.Small.Opacity == 0, "no overlapping titles");
                double height = widget.Pill.Height;
                widget.Expand(false);
                check(widget.Pill.Height == height, "reverse from current frame");
                Checks.RenderFor(65);
                widget.Expand(true);
            }
            Checks.RenderFor(480);
            Snapshot(widget);
            check(Math.Abs(widget.Pill.ActualHeight - 166) <= .51 && widget.Heart.Visibility == Visibility.Visible, "finished expansion");
            widget.HandlePress(widget.Cover, 1);
            widget.HandleRelease(new Point());
            widget.HandlePress(widget.Cover, 2);
            check(!suspended && !widget.Full.IsHitTestVisible, "capsule double click collapses once");
            Checks.RenderFor(410);
            Snapshot(widget);
            check(Math.Abs(widget.Pill.ActualHeight - 40) <= .51 && !widget.Full.IsHitTestVisible, "finished collapse");
            CheckSwipe(widget, settings, state, track, check);
            check(!suspended, "swipe never suspends the app");
            settings.Visualizer.IsChecked = false;
            settings.Visualizer.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            check(widget.Pill.Width == 176 && widget.Meter.Visibility == Visibility.Collapsed, "no visualizer");
            Click(settings.SuspendButton);
            check(suspended, "settings button still requests suspension");
            settings.Close();
            widget.Close();
            var restored = new Widget(null, new SpotifySession(new SpotifyChecks()), Preferences.Load(path));
            check(restored.CapsuleBody.Visibility == Visibility.Visible && restored.Pill.Width == 176, "restart in capsule mode");
            CheckPause(restored, track, state, check);
            restored.Close();
            check(!restored.TimersActive, "closed with pending timeout");

            // Exercise the real HWND positioning without showing a second player
            // or selecting a media session from the machine running the test.
            var hiddenOptions = Preferences.Load(path);
            hiddenOptions.HideIdle = false;
            var media = new MusHotbar.Media(Application.Current.Dispatcher, _ => null);
            var hidden = new Widget(media, new SpotifySession(new SpotifyChecks()), hiddenOptions) { Opacity = 0 };
            hidden.Show();
            Checks.RenderFor(240);
            check(IsToolWindow(hidden), "capsule excluded from Alt+Tab after show");
            var origin = hidden.PointToScreen(new Point(0, hidden.Pill.Margin.Top));
            var expected = Dock.LocateCapsule(0, hiddenOptions.CapsuleOffset);
            check(Math.Abs(origin.X - expected.X) <= 1 && Math.Abs(origin.Y - expected.Y) <= 1, $"native placement {origin} vs {expected}");
            check(hidden.Opacity == 0 && !hidden.IsHitTestVisible && !hidden.Capturing, "hide idle capsule");
            hidden.Close();
            check(!hidden.TimersActive && !media.Connected, "capsule teardown");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            File.Delete(path);
        }
    }

    static void CheckSwipe(Widget widget, SettingsWindow settings, Playback state, Track song, Action<bool, string> check)
    {
        var start = new Point(180, 24);
        foreach (var end in new[] { new Point(205, 24), new Point(180, 100), new Point(240, 110) })
        {
            widget.HandlePress(widget.Cover, 1, start);
            widget.HandleRelease(end);
            check(!widget.ManuallyHidden && !widget.Full.IsHitTestVisible, "short or vertical drag cancels click");
        }
        widget.HandlePress(widget.Cover, 1, start);
        widget.TrackSwipe(new Point(245, 24));
        check(widget.SwipeShift.X > 0 && !widget.ManuallyHidden, "follow pointer to right");
        widget.HandleRelease(new Point(270, 24));
        check(widget.ManuallyHidden && !widget.IsHitTestVisible, "right swipe hides without capturing clicks");
        widget.ShowPlayback(state with { Playing = false });
        widget.ShowSong(song, false);
        widget.ShowPlayback(state);
        Checks.RenderFor(370);
        check(widget.Opacity == 0 && !widget.Capturing && !widget.TimersActive, "hidden across song and playback changes");
        check(settings.RestoreButton.Visibility == Visibility.Visible, "tray settings can restore hidden capsule");
        int windows = Application.Current.Windows.Count;
        widget.HandleShortcut();
        check(!widget.ManuallyHidden && Application.Current.Windows.Count == windows && !widget.RestoreCapsule(),
            "first shortcut restores without opening Spotify, second is free");
        check(settings.RestoreButton.Visibility == Visibility.Collapsed, "settings follow hotkey");
        Checks.RenderFor(800);
        check(widget.IsHitTestVisible && widget.Opacity == 1 && widget.SwipeShift.X == 0, "back at original position");
        widget.Expand(true, false);
        widget.ShowPlayback(state with { Playing = false });
        widget.HandlePress(widget.TitleText, 1, start);
        widget.TrackSwipe(new Point(100, 25));
        check(widget.SwipeShift.X < 0 && widget.Full.IsHitTestVisible, "expanded capsule follows pointer to left");
        widget.HandleRelease(new Point(-32, 23));
        check(widget.ManuallyHidden, "left swipe dismisses expanded capsule");
        Click(settings.RestoreButton);
        check(!widget.ManuallyHidden, "settings restore during left swipe exit");
        Checks.RenderFor(790);
        check(widget.IsHitTestVisible && widget.Pill.Height == 40 && widget.Play.IsEnabled, "restore paused track in compact mode");
        widget.ShowPlayback(state);
    }

    static void CheckPause(Widget widget, Track song, Playback state, Action<bool, string> check)
    {
        var paused = state with { Playing = false };
        widget.ShowSong(song, false);
        widget.ShowPlayback(state);
        widget.ShowPlayback(paused);
        check(!widget.IsHitTestVisible, "compact pause stops input immediately");
        Checks.RenderFor(550);
        check(widget.Opacity == 0 && !widget.TimersActive, "paused with track still present");
        check(!widget.RestoreCapsule(), "auto-hide leaves Spotify shortcut alone");
        widget.ShowPlayback(state);
        Checks.RenderFor(180);
        if (SystemParameters.ClientAreaAnimation)
            check(widget.Droplet.Visibility == Visibility.Visible && widget.Droplet.Data != null, "drop visible");
        widget.ShowPlayback(paused);
        Checks.RenderFor(60);
        widget.ShowPlayback(state);
        Checks.RenderFor(760);
        check(widget.Opacity == 1 && widget.IsHitTestVisible && widget.Droplet.Visibility == Visibility.Collapsed, "reverse interrupted animation");
        widget.Expand(true, false);
        widget.ShowPlayback(paused);
        Checks.RenderFor(5150);
        check(widget.IsHitTestVisible && widget.Full.IsHitTestVisible, "paused while expanded");
        check(widget.Play.IsEnabled, "can resume from expanded capsule");
        widget.Expand(false, false);
        Checks.RenderFor(240);
        widget.ShowPlayback(state);
        check(!widget.TimersActive && widget.Opacity == 1, "resume cancels grace");
        widget.Expand(true, false);
        widget.ShowPlayback(paused);
        widget.Expand(false, false);
        Checks.RenderFor(300);
        widget.Expand(true, false);
        Checks.RenderFor(250);
        widget.Expand(false, false);
        Checks.RenderFor(2800);
        widget.ShowPlayback(paused);
        Checks.RenderFor(1900);
        check(widget.IsHitTestVisible && widget.Opacity == 1, "five seconds from last collapse");
        Checks.RenderFor(950);
        check(!widget.IsHitTestVisible && widget.Opacity == 0 && !widget.TimersActive, "repeated pause events do not prolong grace");
        widget.ShowPlayback(state);
        Checks.RenderFor(740);
        widget.Expand(true, false);
        widget.ShowPlayback(paused);
        widget.Expand(false, false);
    }
}
