using System.Threading;
using System.Windows.Controls;
using System.Windows.Input;

namespace MusHotbar;

internal partial class SpotifyWindow
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    CancellationTokenSource? playerSession;
    SpotifyPlayback? remote;
    Playback playback = new();
    long nextSync;
    int revision;
    bool reading, sending, saving, liked;
    string? currentUri, coverUrl;

    void InitializePlayer()
    {
        SeekBar.Seek += fraction => Send("seek", fraction);
        SeekBar.Preview += DrawTime;
        timer.Tick += Tick;
        widget.Player.TrackChanged += SongChanged;
        widget.Player.Changed += PlaybackChanged;
    }

    void StopPlayer()
    {
        timer.Stop();
        widget.Player.TrackChanged -= SongChanged;
        widget.Player.Changed -= PlaybackChanged;
        playerSession?.Cancel();
        playerSession?.Dispose();
        playerSession = null;
    }

    void ResetPlayer()
    {
        playerSession?.Cancel();
        playerSession?.Dispose();
        playerSession = spotify.Connected ? CancellationTokenSource.CreateLinkedTokenSource(life.Token) : null;
        remote = null;
        reading = saving = sending = false;
        ShowPlayer();
        if (spotify.Connected) RefreshPlayer();
    }

    void PlaybackChanged()
    {
        if (remote == null) ShowPlayer();
        else if (widget.Player.Song.IsSpotify && widget.Player.Song.Title == remote.Title &&
            (widget.Player.State.Playing != remote.State.Playing || Math.Abs(widget.Player.State.Current - remote.State.Current) > 2)
            && !reading && nextSync - Environment.TickCount64 > 500) ScheduleRefresh();
    }

    void SongChanged()
    {
        ShowPlayer();
        ScheduleRefresh();
    }

    void ScheduleRefresh()
    {
        revision++;
        nextSync = Environment.TickCount64 + 500;
    }

    void Tick(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized) return;
        if (playback.Playing && playback.Length > 0 && !SeekBar.Dragging) DrawTime();
        if (playerSession != null && !reading && !sending && Environment.TickCount64 >= nextSync) RefreshPlayer();
    }

    async void RefreshPlayer()
    {
        if (playerSession == null || reading) return;
        var ct = playerSession.Token;
        int version = revision;
        reading = true;
        try
        {
            var result = await spotify.ReadPlayer(ct);
            if (ct.IsCancellationRequested || version != revision) return;
            remote = result;
            ShowPlayer();
            double remaining = playback.Length - playback.Current;
            var delay = playback.Playing && remaining > 0 ? Math.Min(12, remaining + .6) : 12;
            nextSync = Environment.TickCount64 + (long)(1000 * delay);
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested || version != revision) return;
            nextSync = Environment.TickCount64 + 30000;
            remote = null;
            ShowPlayer();
            PlayerBar.ToolTip = SpotifySession.Explain(ex);
        }
        finally { if (!ct.IsCancellationRequested) reading = false; }
    }

    void ShowPlayer()
    {
        var local = widget.Player.Song;
        bool active = remote != null || local.IsSpotify;
        timer.IsEnabled = spotify.Connected || (local.IsSpotify && widget.Player.State.Playing);
        PlayerBar.Visibility = active || spotify.Connected ? Visibility.Visible : Visibility.Collapsed;
        playback = remote?.State ?? (local.IsSpotify ? widget.Player.State : new Playback());
        var uri = remote?.Id.Length == 22 ? "spotify:track:" + remote.Id : null;
        var title = remote?.Title ?? (local.IsSpotify ? local.Title : "Выберите трек");
        if (PlayerTitle.Text != title || uri != currentUri)
        {
            if (SeekBar.Dragging) SeekBar.ReleaseMouseCapture();
            PlayerCover.Background = null;
            coverUrl = null;
        }
        PlayerTitle.Text = title;
        PlayerArtist.Text = remote?.Artist ?? (local.IsSpotify ? local.Artist : "Откройте Spotify на нужном устройстве");
        PlayerBar.ToolTip = remote?.Device is { Length: > 0 } device ? "Spotify Connect · " + device : null;
        if (local.IsSpotify && local.Title == title && local.Art != null && (remote == null || local.Artist == remote.Artist))
        {
            PlayerCover.Background = widget.Cover.Background;
            coverUrl = null;
        }
        else if (remote?.Picture is { } picture && coverUrl != picture)
        {
            coverUrl = picture;
            PlayerCover.Background = new ImageBrush(new BitmapImage(new Uri(picture))) { Stretch = Stretch.Uniform };
        }
        if (uri != currentUri)
        {
            currentUri = uri;
            liked = false;
            if (uri != null && playerSession != null) ReadFavorite(uri, playerSession.Token);
        }
        ShowFavorite();
        PlayShape.Data = playback.Playing ? Widget.PauseShape : Widget.PlayShape;
        ToggleSong.ToolTip = playback.Playing ? "Пауза" : "Воспроизвести";
        PrevSong.IsEnabled = playback.Previous;
        ToggleSong.IsEnabled = playback.Toggle;
        NextSong.IsEnabled = playback.Next;
        Timeline.Visibility = playback.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SeekBar.CanSeek = playback.Seek;
        SeekBar.Cursor = playback.Seek ? Cursors.Hand : Cursors.Arrow;
        SeekBar.Accent = (Brush)Resources["Spectrum"];
        SeekBar.Thumb = (Brush)Resources["Ink"];
        SeekBar.Rail = (Brush)Resources["Line"];
        Duration.Text = Widget.Time(playback.Length);
        DrawTime();
    }

    void DrawTime()
    {
        if (!SeekBar.Dragging) SeekBar.Fraction = playback.Length > 0 ? playback.Current / playback.Length : 0;
        Elapsed.Text = Widget.Time(SeekBar.Fraction * playback.Length);
        SeekBar.InvalidateVisual();
    }

    void Transport(object sender, RoutedEventArgs e) => Send((string)((Button)sender).Tag);

    async void Send(string command, double fraction = 0)
    {
        if (sending) return;
        var ct = playerSession?.Token ?? life.Token;
        sending = true;
        revision++;
        Status.Text = "";
        try
        {
            if (remote != null)
            {
                var state = playback;
                await spotify.Control(command, state, fraction, ct);
                if (ct.IsCancellationRequested) return;
                if (command is "toggle" or "seek")
                {
                    var updated = state with
                    {
                        Playing = command == "toggle" ? !state.Playing : state.Playing,
                        Position = command == "seek" ? state.Length * fraction : state.Current,
                        Stamp = Environment.TickCount64
                    };
                    remote = remote with { State = updated };
                    ShowPlayer();
                }
            }
            else if (widget.Player.Song.IsSpotify && !await widget.Player.Send(command, fraction))
                Status.Text = "Spotify не выполнил команду.";
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Status.Text = SpotifySession.Explain(ex); }
        finally
        {
            if (!ct.IsCancellationRequested) { sending = false; ScheduleRefresh(); }
        }
    }

    void ShowFavorite()
    {
        SaveSong.Visibility = currentUri != null ? Visibility.Visible : Visibility.Collapsed;
        SaveSong.IsEnabled = !saving;
        SaveSong.ToolTip = liked ? "В любимых Spotify" : "Добавить в любимые";
        MiniHeart.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, liked ? "Spectrum" : "EmptyButton");
    }

    async void ReadFavorite(string uri, CancellationToken ct)
    {
        try
        {
            if (await spotify.IsSaved(uri, ct) && !ct.IsCancellationRequested && currentUri == uri)
            {
                liked = true;
                ShowFavorite();
            }
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested && currentUri == uri) SaveSong.ToolTip = SpotifySession.Explain(ex); }
    }

    internal void Saved(string uri)
    {
        if (currentUri == uri) { liked = true; ShowFavorite(); }
        RefreshLiked();
    }

    async void SaveCurrent(object sender, RoutedEventArgs e)
    {
        if (currentUri is not { } uri || playerSession == null || saving || liked) return;
        var ct = playerSession.Token;
        saving = true;
        ShowFavorite();
        try
        {
            await spotify.SaveTrack(uri, ct);
            if (ct.IsCancellationRequested) return;
            Saved(uri);
            widget.Saved(uri);
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Status.Text = SpotifySession.Explain(ex); }
        finally { if (!ct.IsCancellationRequested) { saving = false; ShowFavorite(); } }
    }
}
