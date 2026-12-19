using Tmds.DBus;
using SkiaSharp;

namespace MusHotbar;

internal record Track(string Title, string Artist, Bitmap? Art, Palette Theme, bool IsSpotify = false)
{
    public static readonly Track Empty = new("MusHotbar", "Нет воспроизведения", null, Palette.Neutral);
}

internal record Playback(bool Playing = false, bool Previous = false, bool Toggle = false, bool Next = false,
    bool Seek = false, double Start = 0, double Length = 0, double Position = 0, long Stamp = 0, double Rate = 1)
{
    public static string Time(double seconds)
    {
        int value = (int)Math.Clamp(seconds, 0, int.MaxValue);
        return $"{value / 60}:{value % 60:00}";
    }
    public double Current => Math.Clamp(Position + (Playing ? (Environment.TickCount64 - Stamp) * Rate / 1000 : 0), 0, Length);
}


[DBusInterface("org.mpris.MediaPlayer2.Player")]
public interface IPlayer : IDBusObject
{
    Task<IDictionary<string, object>> GetAllAsync();
    Task PlayPauseAsync();
    Task PreviousAsync();
    Task NextAsync();
    Task SetPositionAsync(ObjectPath track, long microseconds);
}

internal record Snapshot(string Bus, string Id, string Title, string Artist, string Cover, Playback State)
{
    internal static Snapshot Parse(string bus, IDictionary<string, object> values)
    {
        T Value<T>(string key, T fallback) => values.TryGetValue(key, out var item) && item is T value ? value : fallback;
        var meta = Value<IDictionary<string, object>>("Metadata", new Dictionary<string, object>());
        string Text(string key) => meta.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
        var title = Text("xesam:title");
        var artist = meta.TryGetValue("xesam:artist", out var names) && names is IEnumerable<string> artists
            ? string.Join(", ", artists) : Text("xesam:artist");
        string id = Text("mpris:trackid");
        double duration = long.TryParse(Text("mpris:length"), out long length) ? length / 1e6 : 0;
        bool playing = Value("PlaybackStatus", "") == "Playing";
        return new(bus, id, title, artist, Text("mpris:artUrl"),
            new(playing, Value("CanGoPrevious", false), Value(playing ? "CanPause" : "CanPlay", false),
                Value("CanGoNext", false), Value("CanSeek", false) && duration > 0 && id.StartsWith('/'),
                0, duration, Value("Position", 0L) / 1e6, Environment.TickCount64, Value("Rate", 1d)));
    }
}

internal sealed class Media : IDisposable
{
    readonly CancellationTokenSource life = new();
    Snapshot? selected;
    public event Action<Snapshot?>? Changed;
    public bool Suspended { get; set; }
    const string Prefix = "org.mpris.MediaPlayer2.";
    static IPlayer Proxy(string bus) => Connection.Session.CreateProxy<IPlayer>(bus, "/org/mpris/MediaPlayer2");

    static async Task<Snapshot?> Query(string name)
    {
        try
        {
            var values = await Proxy(name).GetAllAsync().WaitAsync(TimeSpan.FromSeconds(2));
            var item = Snapshot.Parse(name, values);
            return item.Title == "" ? null : item;
        }
        catch (Exception e) { Log.Error(e); return null; }
    }

    // Poll independently of rendering. Prefer playing sources, keeping the previous player on ties.
    internal async Task Watch()
    {
        var token = life.Token;
        while (!token.IsCancellationRequested)
        {
            if (!Suspended)
            {
                try
                {
                    var names = await Connection.Session.ListServicesAsync().WaitAsync(TimeSpan.FromSeconds(3));
                    var sources = await Task.WhenAll(names.Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Select(Query));
                    var current = sources.OfType<Snapshot>().OrderByDescending(s => s.State.Playing)
                        .ThenByDescending(s => s.Bus == selected?.Bus).FirstOrDefault();
                    if (token.IsCancellationRequested) return;
                    if (!Suspended && (current != null || selected != null)) Changed?.Invoke(selected = current);
                }
                catch (Exception e) { Log.Error(e); }
            }
            await Task.Delay(Suspended || selected == null ? 1300 : 500);
        }
    }

    internal async Task Send(string command, double fraction = 0)
    {
        if (selected is not { } item || Suspended) return;
        try
        {
            var player = Proxy(item.Bus);
            await (command switch
            {
                "prev" when item.State.Previous => player.PreviousAsync(),
                "next" when item.State.Next => player.NextAsync(),
                "toggle" when item.State.Toggle => player.PlayPauseAsync(),
                "seek" when item.State.Seek => player.SetPositionAsync(new ObjectPath(item.Id),
                    (long)(Math.Clamp(fraction, 0, .99999) * item.State.Length * 1e6)),
                _ => Task.CompletedTask
            }).WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception e) { Log.Error(e); }
    }

    public void Dispose() => life.Cancel();
}

internal static class Covers
{
    static readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { MaxResponseContentBufferSize = 8 * 1024 * 1024, Timeout = TimeSpan.FromSeconds(8) };

    internal static async Task<(Bitmap? Art, Palette Theme)> Load(string? url, CancellationToken token)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return (null, Palette.Neutral);
            byte[] data;
            if (uri.IsFile && uri.IsLoopback && new FileInfo(uri.LocalPath).Length is > 0 and <= 8388608)
                data = await File.ReadAllBytesAsync(uri.LocalPath, token);
            else if (uri.Scheme == "https" && !uri.IsLoopback && uri.IsDefaultPort && uri.UserInfo.Length == 0)
                data = await http.GetByteArrayAsync(uri, token);
            else return (null, Palette.Neutral);
            return await Task.Run(() =>
            {
                using var codec = SKCodec.Create(new MemoryStream(data));
                if (codec == null || (long)codec.Info.Width * codec.Info.Height > 16000000)
                    return ((Bitmap?)null, Palette.Neutral);
                using var image = SKBitmap.Decode(codec);
                if (image == null) return (null, Palette.Neutral);
                return (Bitmap.DecodeToWidth(new MemoryStream(data), 320), Palette.From(image));
            }, token);
        }
        catch (Exception e) { if (!token.IsCancellationRequested) Log.Error(e); return (null, Palette.Neutral); }
    }
}
