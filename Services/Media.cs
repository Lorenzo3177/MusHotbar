using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace MusHotbar;

internal record Track(string Title, string Artist, BitmapSource? Art, Palette Theme, bool IsSpotify = false)
{
    public static readonly Track Empty = new("MusHotbar", "Нет воспроизведения", null, Palette.Neutral);
}

internal record Playback(bool Playing = false, bool Previous = false, bool Toggle = false, bool Next = false,
    bool Seek = false, double Start = 0, double Length = 0, double Position = 0, long Stamp = 0, double Rate = 1)
{
    public double Current => Math.Clamp(Position + (Playing ? (Environment.TickCount64 - Stamp) * Rate / 1000 : 0), 0, Length);
}

internal sealed class Media(Dispatcher dispatcher, Func<Manager, Session?>? selector = null) : IDisposable
{
    Manager? manager;
    Session? session;
    int revision;
    bool closed;
    internal bool Connected => manager != null || session != null;
    public Track Song { get; private set; } = Track.Empty;
    public Playback State { get; private set; } = new();
    public event Action? Changed;
    public event Action? TrackChanged;

    public async Task Connect()
    {
        if (closed) return;
        try
        {
            var next = await Manager.RequestAsync();
            if (closed) return;
            Disconnect();
            manager = next;
            manager.CurrentSessionChanged += ActiveChanged;
            manager.SessionsChanged += ListChanged;
            Select();
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    void ActiveChanged(Manager sender, CurrentSessionChangedEventArgs args) => dispatcher.InvokeAsync(Select);
    void ListChanged(Manager sender, SessionsChangedEventArgs args) => dispatcher.InvokeAsync(Select);
    void InfoChanged(Session sender, MediaPropertiesChangedEventArgs args) => dispatcher.InvokeAsync(ReadSong);
    void TimeChanged(Session sender, TimelinePropertiesChangedEventArgs args) => dispatcher.InvokeAsync(ReadState);
    void PlayChanged(Session sender, PlaybackInfoChangedEventArgs args) => dispatcher.InvokeAsync(ReadState);

    void Select()
    {
        if (closed) return;
        try
        {
            var next = manager == null ? null : selector == null ? manager.GetCurrentSession() : selector(manager);
            if (session == next && (next != null || Song == Track.Empty)) { ReadState(); return; }
            Detach();
            session = next;
            if (session != null)
            {
                session.MediaPropertiesChanged += InfoChanged;
                session.TimelinePropertiesChanged += TimeChanged;
                session.PlaybackInfoChanged += PlayChanged;
            }
            if (Song != Track.Empty)
            {
                Song = Track.Empty;
                TrackChanged?.Invoke();
            }
            ReadState();
            ReadSong();
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    async void ReadSong()
    {
        var source = session;
        int id = ++revision;
        if (source == null || closed) return;
        try
        {
            var data = await source.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            if (id != revision) return;
            var title = string.IsNullOrWhiteSpace(data?.Title) ? "Без названия" : data.Title.Trim();
            var artist = data?.Artist?.Trim() ?? "";
            BitmapSource? art = null;
            Palette theme = Palette.Neutral;
            if (data?.Thumbnail is { } thumb)
            {
                try
                {
                    (art, theme) = await Task.Run(async () =>
                    {
                        using var stream = await thumb.OpenReadAsync();
                        if (stream.Size is 0 or > 16777216) throw new InvalidDataException("Thumbnail size");
                        using var reader = new DataReader(stream.GetInputStreamAt(0));
                        var bytes = new byte[(int)stream.Size];
                        await reader.LoadAsync((uint)bytes.Length);
                        reader.ReadBytes(bytes);
                        using var input = new MemoryStream(bytes);
                        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        int w = decoder.Frames[0].PixelWidth, h = decoder.Frames[0].PixelHeight;
                        if (w <= 0 || h <= 0 || (long)w * h > 64000000) throw new InvalidDataException("Thumbnail dimensions");
                        input.Position = 0;
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        if (w >= h) image.DecodePixelWidth = 160; else image.DecodePixelHeight = 160;
                        image.StreamSource = input;
                        image.EndInit();
                        image.Freeze();
                        return (image, Palette.From(image));
                    }).WaitAsync(TimeSpan.FromSeconds(4));
                }
                catch (Exception ex) { Log.Error(ex); }
            }
            if (id != revision) return;
            Song = new(title, artist, art, theme, source.SourceAppUserModelId.Contains("Spotify", StringComparison.OrdinalIgnoreCase));
            TrackChanged?.Invoke();
            ReadState();
        }
        catch (Exception ex)
        {
            if (id != revision) return;
            Log.Error(ex);
            Song = Track.Empty;
            TrackChanged?.Invoke();
        }
    }

    public void ReadState()
    {
        if (closed) return;
        try
        {
            if (session == null) State = new();
            else
            {
                var info = session.GetPlaybackInfo();
                var controls = info.Controls;
                var timeline = session.GetTimelineProperties();
                bool playing = info.PlaybackStatus == Status.Playing;
                double rate = info.PlaybackRate ?? 1;
                double length = Math.Max(0, (timeline.EndTime - timeline.StartTime).TotalSeconds);
                double age = (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds;
                double pos = (timeline.Position - timeline.StartTime).TotalSeconds;
                if (playing && age is > 0 and < 86400) pos += age * rate;
                State = new(playing, controls.IsPreviousEnabled, controls.IsPlayPauseToggleEnabled ||
                    (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled), controls.IsNextEnabled,
                    controls.IsPlaybackPositionEnabled && length > 0, timeline.StartTime.TotalSeconds, length,
                    Math.Clamp(pos, 0, length), Environment.TickCount64, rate);
            }
        }
        catch (Exception ex) { State = new(); Log.Error(ex); }
        Changed?.Invoke();
    }

    public async Task<bool> Send(string command, double fraction = 0)
    {
        var s = session;
        if (s == null) return false;
        try
        {
            var action = command switch
            {
                "prev" when State.Previous => s.TrySkipPreviousAsync(),
                "next" when State.Next => s.TrySkipNextAsync(),
                "toggle" when State.Toggle && s.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled => s.TryTogglePlayPauseAsync(),
                "toggle" when State.Toggle => State.Playing ? s.TryPauseAsync() : s.TryPlayAsync(),
                "seek" when State.Seek => s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(
                    State.Start + State.Length * Math.Clamp(fraction, 0, 1)).Ticks),
                _ => null
            };
            if (action == null || !await action) return false;
            await Task.Delay(180);
            if (session == s) ReadState();
            return true;
        }
        catch (Exception ex) { Log.Error(ex); return false; }
    }

    void Detach()
    {
        revision++;
        var old = session;
        session = null;
        if (old == null) return;
        old.MediaPropertiesChanged -= InfoChanged;
        old.TimelinePropertiesChanged -= TimeChanged;
        old.PlaybackInfoChanged -= PlayChanged;
    }

    void Disconnect()
    {
        if (manager != null)
        {
            manager.CurrentSessionChanged -= ActiveChanged;
            manager.SessionsChanged -= ListChanged;
            manager = null;
        }
        Detach();
    }

    public void Dispose() { closed = true; Disconnect(); }
}
