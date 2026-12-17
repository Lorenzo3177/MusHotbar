using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MusHotbar;

internal sealed class SpotifyChecks : HttpMessageHandler
{
    const string Id = "0123456789ABCDEFGHIJKL";
    static readonly object Song = new { type = "track", id = Id, name = "Sunset Drive", duration_ms = 268000, artists = new[] { new { name = "FM-84" } } };
    internal bool liked;
    internal string? playback;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (req.Headers.Authorization?.Scheme != "Bearer" || req.RequestUri?.Host != "api.spotify.com") throw new Exception("Host");
        string path = req.RequestUri.AbsolutePath[4..];
        if (req.Method == HttpMethod.Put)
        {
            if (path == "me/library" && Uri.UnescapeDataString(req.RequestUri.Query) == "?uris=spotify:track:" + Id) liked = true;
            else if (path == "me/player/play") playback = await req.Content!.ReadAsStringAsync(ct);
            else throw new Exception("PUT " + path);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        object data = path switch
        {
            "me/tracks" => new { items = new[] { new { track = Song } }, next = "page2" },
            "me/albums" => new { items = new[] { new { album = new { name = "Album", type = "album", id = Id } } } },
            "me/playlists" => new { items = new[] { new { name = "Mix", type = "playlist", id = Id } } },
            "playlists/" + Id + "/items" => new { items = new object[] { new { item = Song }, new { track = Song } } },
            "albums/" + Id + "/tracks" => new { items = new[] { Song } },
            "search" when req.RequestUri.Query.Contains("A%26B") => new { tracks = new { items = new[] { Song } } },
            "me/player/currently-playing" => new { item = Song, context = new { uri = SpotifySession.DjUri } },
            "me/library/contains" => new[] { liked },
            _ => throw new Exception("GET " + path)
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data)) };
    }

    internal static async Task TestApi()
    {
        static void Expect(bool value) { if (!value) throw new Exception("Spotify API assertion failed"); }
        Expect(SpotifySession.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");
        using var limit = new CancellationTokenSource(5000);
        var ct = limit.Token;
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        var wait = SpotifySession.ReceiveCode(tcp, "expected", ct);
        foreach (var state in new[] { "wrong", "expected" })
        {
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)tcp.LocalEndpoint, ct);
            using var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET /callback?code={state}&state={state} HTTP/1.1\r\nHost: {tcp.LocalEndpoint}\r\n\r\n"), ct);
            await stream.ReadAsync(new byte[512], ct);
        }
        Expect(await wait == "expected");
        var handler = new SpotifyChecks();
        using var api = new SpotifySession(handler);
        var s = new Track("Sunset Drive", "FM-84", null, Palette.Neutral, true);
        Expect(await api.Inspect(s with { Artist = "Another" }, ct) == null);
        Expect(await api.Inspect(s, ct) is { Liked: false, Dj: true });
        await api.SaveTrack("spotify:track:" + Id, ct);
        Expect(await api.Inspect(s, ct) is { Liked: true });
        foreach (var shelf in Enum.GetValues<Shelf>())
        {
            var selection = new Selection(shelf, "A&B", Id);
            var result = await api.Browse(selection, ct);
            Expect(result.Items.Length == (shelf == Shelf.Playlist ? 2 : 1));
            if (shelf == Shelf.Liked) Expect(result.Next == 1);
            await api.Play(result.Items[0], selection, ct);
            Expect(handler.playback!.Contains(Id));
            Expect(handler.playback.Contains("offset") == (shelf is Shelf.Playlist or Shelf.Album));
        }
        Expect(await api.StartDj(ct) && handler.playback!.Contains(SpotifySession.DjUri));
        Console.WriteLine("OK OAuth callback, state, PKCE, search, shelves, playlist formats, favorite, playback, DJ");
    }

    internal static void Preview(BitmapSource[] art)
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var handler = new SpotifyChecks();
        using var session = new SpotifySession(handler);
        var widget = new Widget(null, session);
        widget.ShowSong(new Track("Sunset Drive", "FM-84", art[1], Palette.From(art[1]), true), false);
        widget.Expand(true, false);
        widget.ShowPlayback(new Playback(false, true, true, true, true, 0, 268, 84));
        var mini = new SpotifyWindow(widget, session) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        mini.Show();
        Checks.RenderFor(650);
        if (mini.Items.Items.Count != 1 || widget.Heart.Visibility != Visibility.Visible || widget.DjLink.Visibility != Visibility.Visible)
            throw new Exception("Missing library, heart or DJ");
        widget.Heart.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Checks.RenderFor(350);
        if (!handler.liked) throw new Exception("Missing like action");

        string[] names = { "Sunset Drive", "Ocean Floor", "Porcelain Sky", "Blue Hour", "After the Rain" };
        string[] artists = { "FM-84", "June Lights", "Slow Motion", "Northern Line", "Dusk Avenue", "Analog Club", "Echo Lake" };
        var paths = art.Select((a, i) =>
        {
            var path = Path.Combine(AppContext.BaseDirectory, "sample" + i + ".png");
            Checks.Save(a, path);
            return path;
        }).ToArray();
        mini.Items.ItemsSource = names.Select((title, i) => new MusicRow("track", Id, title, artists[i], paths[(i + 1) % paths.Length], i)
        { Duration = Widget.Time(268 - i * 11) }).ToArray();
        widget.ShowPlayback(new Playback(true, true, true, true, true, 0, 268, 84, Environment.TickCount64));
        mini.PlayShape.Data = widget.PlayIcon.Data;
        mini.PrevSong.IsEnabled = mini.NextSong.IsEnabled = mini.ToggleSong.IsEnabled = true;
        mini.Range.Text = "1 – 5";
        mini.NextPage.IsEnabled = false;
        mini.Panel.UpdateLayout();
        Checks.RenderFor(150);
        Render(mini.Panel, 494, 610, "dist/spotify.png");
        widget.ShowPlayback(new Playback(true, true, true, true, true, 0, 268, 84, Environment.TickCount64));
        Render(widget.Scene, 546, 48, "dist/spotify-widget.png");
        session.Logout();
        Checks.RenderFor(120);
        Render(mini.Panel, 494, 610, "dist/spotify-login.png");
        mini.Close();
        widget.Close();
        Console.WriteLine("OK mini window and widget actions");
    }
    static void Render(FrameworkElement element, int w, int h, string path)
    {
        element.Measure(new Size(w, h));
        element.Arrange(new Rect(0, 0, w, h));
        element.UpdateLayout();
        var image = new RenderTargetBitmap(2 * w, 2 * h, 192, 192, PixelFormats.Pbgra32);
        image.Render(element);
        Checks.Save(image, path);
    }
}
