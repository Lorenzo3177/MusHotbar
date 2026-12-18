using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using MusHotbar;

internal static class SessionCheck
{
    static async Task Until(Func<bool> test, string name)
    {
        for (int i = 0; i < 60; i++)
        {
            if (test()) { Console.WriteLine("OK " + name); return; }
            await Task.Delay(100);
        }
        throw new TimeoutException(name);
    }

    public static async Task Run()
    {
        using var player = new MediaPlayer { IsMuted = true };
        player.CommandManager.IsEnabled = false;
        var control = player.SystemMediaTransportControls;
        control.IsEnabled = true;
        control.IsNextEnabled = control.IsPreviousEnabled = control.IsPauseEnabled = control.IsPlayEnabled = true;
        string? received = null;
        control.ButtonPressed += (_, args) => received = args.Button.ToString();
        double sought = -1;
        control.PlaybackPositionChangeRequested += (_, args) => sought = args.RequestedPlaybackPosition.TotalSeconds;
        var display = control.DisplayUpdater;
        var title = Guid.NewGuid().ToString();
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = title;
        display.MusicProperties.Artist = "MusHotbar QA";
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(File.ReadAllBytes("dist/preview.png"));
            await writer.StoreAsync();
            writer.DetachStream();
        }
        stream.Seek(0);
        display.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
        display.Update();
        control.PlaybackStatus = MediaPlaybackStatus.Playing;
        control.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero,
            EndTime = TimeSpan.FromSeconds(200),
            Position = TimeSpan.FromSeconds(37),
            MinSeekTime = TimeSpan.Zero,
            MaxSeekTime = TimeSpan.FromSeconds(200)
        });
        var manager = await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        string? source = null;
        for (int i = 0; i < 30 && source == null; i++)
        {
            foreach (var session in manager.GetSessions())
                if ((await session.TryGetMediaPropertiesAsync())?.Title == title) source = session.SourceAppUserModelId;
            await Task.Delay(100);
        }
        if (source == null) throw new Exception("Test session unavailable");
        Media NewMedia() => new Media(Application.Current.Dispatcher,
            m => m.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId == source));
        Media? current = null;
        using var tray = new TrayHost(() => new Widget(current = NewMedia(), options: new Preferences { Capsule = false }),
            () => throw new Exception("Unexpected exit"));
        tray.Resume();
        var widget = tray.Current!;
        Console.WriteLine($"Ctrl+Backslash registered: {widget.ShortcutBound}");
        var media = current!;
        await Until(() => media.Song.Title == title, "active test session");
        await Until(() => media.Song.Art != null && media.Song.Theme != Palette.Neutral, "cover decode and palette");
        await Until(() => media.State.Playing && media.State.Length == 200, "timeline");
        // Do not activate a window over a game. Automatic hiding keeps media
        // events alive, whereas manual suspension must release them.
        if (widget.Opacity == 0 && Dock.Fullscreen(0, Dock.Locate(widget.Options.Monitor, widget.Options.Offset)))
        {
            if (widget.Capturing || !media.Connected) throw new Exception("Fullscreen state");
            tray.Suspend();
            if (widget.TimersActive || media.Connected || tray.Current != null) throw new Exception("Manual stop");
            tray.ActivateTray();
            await Until(() => current!.Song.Title == title && current.Connected, "resume while fullscreen");
            if (tray.Settings != null) throw new Exception("Settings opened on resume");
            tray.Suspend();
            control.IsEnabled = false;
            Console.WriteLine("OK fullscreen auto-hide, manual suspension and resume. Visible UI tests skipped.");
            return;
        }
        await Until(() => widget.Opacity == 1, "taskbar visible");
        Console.WriteLine($"Widget {widget.PointToScreen(new Point(0, 0))} visible={widget.Opacity} width={widget.Pill.ActualWidth}");
        if (widget.Opacity != 1 || widget.Cover.Background is not System.Windows.Media.ImageBrush)
            throw new Exception("Window or cover not visible");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        widget.HandlePress(widget.OneLine, 1);
        if (!widget.Full.IsHitTestVisible) throw new Exception("Click was delayed");
        Console.WriteLine($"Expansion started in {elapsed.ElapsedMilliseconds} ms");
        await Task.Delay(350);
        if (widget.Pill.ActualWidth < 350 || widget.Full.Opacity != 1 || !widget.Progress.CanSeek)
            throw new Exception("Expanded state");
        Console.WriteLine($"Expanded to {widget.Pill.ActualWidth}");
        foreach (var (cmd, button) in new[] { ("prev", "Previous"), ("next", "Next"), ("toggle", "Pause") })
        {
            if (media.Song.Title != title) throw new Exception("Test session lost");
            received = null;
            bool ok = await media.Send(cmd);
            Console.WriteLine($"{cmd} requested {ok}, {received}");
            await Until(() => received == button || cmd == "toggle" && received == "PlayPause", cmd);
        }
        if (media.Song.Title == title && media.State.Seek)
        {
            await media.Send("seek", .6);
            await Until(() => sought == 120, "seek");
        }
        else throw new Exception("Test session lost or seek unavailable");
        control.PlaybackStatus = MediaPlaybackStatus.Paused;
        await Until(() => !media.State.Playing, "pause event");
        display.MusicProperties.Title = title + "2";
        display.Thumbnail = null;
        display.Update();
        await Until(() => media.Song.Title == title + "2" && media.Song.Theme == Palette.Neutral, "track change, no cover");
        widget.Expand(false);
        await Task.Delay(350);
        if (widget.Pill.ActualWidth > 287 || widget.Small.Opacity != 1) throw new Exception("Collapse");
        control.PlaybackStatus = MediaPlaybackStatus.Playing;
        await Until(() => media.State.Playing, "playing before suspension");
        if (widget.HandlePress(widget.PlayIcon, 2) || widget.HandlePress(widget.Progress, 2))
            throw new Exception("Gesture intercepted transport");
        tray.ActivateTray();
        await Until(() => tray.Settings?.IsVisible == true, "open settings while running");
        var settings = tray.Settings!;
        tray.ActivateTray();
        if (tray.Settings != settings) throw new Exception("Duplicate settings window");
        widget.HandlePress(widget.OneLine, 1);
        widget.HandlePress(widget.OneLine, 2);
        if (tray.Current != widget || !widget.Full.IsHitTestVisible || !media.Connected)
            throw new Exception("Double click should open the hotbar once and keep it running");
        settings.SuspendButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (widget.IsVisible || widget.ShortcutBound || widget.TimersActive || widget.Capturing || media.Connected ||
            tray.Current != null || tray.Settings != null || settings.IsVisible ||
            control.PlaybackStatus != MediaPlaybackStatus.Playing)
            throw new Exception("Suspension incomplete");
        Console.WriteLine("OK suspended, no timers, audio capture or media subscriptions. Player still playing.");
        display.MusicProperties.Title = title + "3";
        display.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
        display.Update();
        tray.ActivateTray();
        if (tray.Settings != null || tray.Current == null || tray.Current == widget)
            throw new Exception("Resume opened settings or no window");
        await Until(() => current!.Song.Title == title + "3" && current.Song.Art != null, "resume reads current track");
        tray.ActivateTray();
        await Until(() => tray.Settings?.IsVisible == true && tray.Settings.Song.Text == title + "3", "next double click opens settings");
        var panel = tray.Settings!;
        var before = panel.Resources["Surface"];
        display.MusicProperties.Title = title + "4";
        display.Thumbnail = null;
        display.Update();
        await Until(() => panel.Song.Text == title + "4" && panel.Resources["Surface"] != before, "settings follow track and palette");
        panel.Close();
        if (tray.Current == null || tray.Settings != null) throw new Exception("Close settings stopped widget");
        var resumed = tray.Current;
        resumed.Expand(true, false);
        resumed.HandlePress(resumed.Cover, 1);
        resumed.HandlePress(resumed.Cover, 2);
        if (tray.Current != resumed || resumed.Full.IsHitTestVisible || !current!.Connected)
            throw new Exception("Double click should collapse the hotbar once and keep it running");
        tray.Suspend();
        if (tray.Current != null || resumed.TimersActive || current!.Connected)
            throw new Exception("Suspension after resume failed");
        Console.WriteLine("OK double clicks keep the widget running after resume");
        control.IsEnabled = false;
    }
}
