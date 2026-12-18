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
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MusHotbar;

internal sealed class SpotifyChecks : HttpMessageHandler
{
    const string Id = "0123456789ABCDEFGHIJKL";
    static readonly object Song = new { type = "track", id = Id, name = "Sunset Drive", duration_ms = 268000, artists = new[] { new { id = Id, name = "FM-84" } } };
    static readonly object Artist = new { type = "artist", id = Id, name = "FM-84", genres = new[] { "synthwave", "retrowave" } };
    static readonly object Album = new { type = "album", id = Id, name = "Atlas", release_date = "2016-04-25", album_type = "album" };
    internal bool liked, paused, idle;
    string? command;
    internal string? playback;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (req.Headers.Authorization?.Scheme != "Bearer" || req.RequestUri?.Host != "api.spotify.com") throw new Exception("Host");
        string path = req.RequestUri.AbsolutePath[4..];
        if (req.Method == HttpMethod.Post && path is "me/player/next" or "me/player/previous")
        {
            command = path;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (req.Method == HttpMethod.Put)
        {
            if (path == "me/library" && Uri.UnescapeDataString(req.RequestUri.Query) == "?uris=spotify:track:" + Id) liked = true;
            else if (path == "me/player/play" && req.Content != null) playback = await req.Content.ReadAsStringAsync(ct);
            else if (path is "me/player/play" or "me/player/pause" or "me/player/seek")
            {
                command = path + req.RequestUri.Query;
                paused = path == "me/player/pause";
            }
            else throw new Exception("PUT " + path);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (path == "me/player" && idle) return new HttpResponseMessage(HttpStatusCode.NoContent);
        string query = Uri.UnescapeDataString(req.RequestUri.Query);
        object data = path switch
        {
            "me/tracks" => new { items = new[] { new { track = Song } }, next = "page2" },
            "me/albums" => new { items = new[] { new { album = new { name = "Album", type = "album", id = Id } } } },
            "me/playlists" => new { items = new[] { new { name = "Mix", type = "playlist", id = Id } } },
            "playlists/" + Id + "/items" => new { items = new object[] { new { item = Song }, new { track = Song } } },
            "albums/" + Id + "/tracks" => new { items = new[] { Song } },
            "me/player" => new { item = Song, progress_ms = 84000, is_playing = !paused, device = new { name = "PC" } },
            "artists/" + Id + "/albums" when query.Contains("limit=10") && query.Contains("include_groups=album")
                => new { items = new[] { Album } },
            "artists/" + Id + "/albums" when query.Contains("include_groups=single")
                => new { items = new[] { new { type = "album", id = Id, name = "Single", album_type = "single" } } },
            "search" when query.Contains("type=artist") => new { artists = new { items = new[] { Artist } } },
            "search" when query.Contains("type=album") => new { albums = new { items = new[] { Album } } },
            "search" when query.Contains("artist:\"") => new { tracks = new { items = new object[] {
                new { type = "track", id = Id, name = "Other", artists = new[] { new { id = "other", name = "FM-84" } } }, Song } } },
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
        foreach (var oauthState in new[] { "wrong", "expected" })
        {
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)tcp.LocalEndpoint, ct);
            using var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET /callback?code={oauthState}&state={oauthState} HTTP/1.1\r\nHost: {tcp.LocalEndpoint}\r\n\r\n"), ct);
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
        var first = new MusicRow("track", Id, "First", "", null, 0);
        var second = first with { Id = "1234567890ABCDEFGHIJKL", Index = 1 };
        var third = first with { Id = "2345678901ABCDEFGHIJKL", Index = 2 };
        await api.Play(second, new Selection(Shelf.Liked, ""), ct, new[] { first, second, third });
        var queue = JsonSerializer.Deserialize<JsonElement>(handler.playback!).GetProperty("uris");
        Expect(queue.GetArrayLength() == 2 && queue[0].GetString() == second.Uri && queue[1].GetString() == third.Uri);
        var results = new Selection(Shelf.Search, "A&B", Filter: Filter.Artist);
        var artist = (await api.Browse(results, ct)).Items.Single();
        Expect(artist.Kind == "artist" && artist.Detail.Contains("synthwave"));
        var album = (await api.Browse(results with { Filter = Filter.Album }, ct)).Items.Single();
        Expect(album.Name == "Atlas" && album.Detail.Contains("2016"));
        var profile = new Selection(Shelf.Artist, artist.Name, Id, Source: artist);
        Expect((await api.Browse(profile with { Filter = Filter.Album }, ct)).Items.Single().Kind == "album");
        Expect((await api.Browse(profile with { Filter = Filter.Single }, ct)).Items.Single().Detail.Contains("EP"));
        await api.Play(artist, profile, ct);
        Expect(handler.playback!.Contains("spotify:artist:" + Id) && !handler.playback.Contains("offset"));
        var state = (await api.ReadPlayer(ct))!.State;
        Expect(state.Playing && state.Seek && state.Length == 268 && state.Position == 84);
        await api.Control("toggle", state, 0, ct);
        Expect(handler.command == "me/player/pause");
        await api.Control("toggle", state with { Playing = false }, 0, ct);
        Expect(handler.command == "me/player/play");
        await api.Control("seek", state, .5, ct);
        Expect(handler.command == "me/player/seek?position_ms=134000");
        await api.Control("next", state, 0, ct);
        Expect(handler.command == "me/player/next");
        await api.Control("prev", state, 0, ct);
        Expect(handler.command == "me/player/previous");
        handler.idle = true;
        Expect(await api.ReadPlayer(ct) == null);
        Expect(await api.StartDj(ct) && handler.playback!.Contains(SpotifySession.DjUri));
        Console.WriteLine("OK OAuth callback, state, PKCE, search, artist, albums, singles, shelves, playlist formats, favorites, queue, controls, DJ");
    }

    internal static void Preview(BitmapSource[] art)
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var handler = new SpotifyChecks();
        using var session = new SpotifySession(handler);
        var widget = new Widget(null, session, new Preferences());
        widget.ShowSong(new Track("Sunset Drive", "FM-84", art[1], Palette.From(art[1]), true), false);
        widget.Expand(true, false);
        widget.ShowPlayback(new Playback(false, true, true, true, true, 0, 268, 84));
        var mini = new SpotifyWindow(widget, session) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        mini.Show();
        Checks.RenderFor(650);
        if (mini.Items.Items.Count != 1 || widget.Heart.Visibility != Visibility.Visible || widget.DjLink.Visibility != Visibility.Visible)
            throw new Exception("Missing library, heart or DJ");
        static void Click(Button b)
        {
            if (!b.IsEnabled || b.Visibility != Visibility.Visible) throw new Exception(b.Name + " unavailable");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Checks.RenderFor(80);
        }
        void ChooseFirst()
        {
            var container = (ContentPresenter)mini.Items.ItemContainerGenerator.ContainerFromIndex(0);
            Click((Button)VisualTreeHelper.GetChild(container, 0));
        }
        if (!mini.SeekBar.CanSeek || mini.Duration.Text != "4:28") throw new Exception("Missing timeline");
        Click(mini.ToggleSong);
        if (!handler.paused || mini.ToggleSong.ToolTip as string != "Воспроизвести") throw new Exception("Pause");
        Click(mini.ToggleSong);
        Click(mini.NextSong);
        if (handler.command != "me/player/next") throw new Exception("Next");
        Click(mini.PrevSong);
        if (handler.command != "me/player/previous") throw new Exception("Previous");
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
        mini.PlayerCover.Background = widget.Cover.Background;
        widget.ShowPlayback(new Playback(true, true, true, true, true, 0, 268, 84, Environment.TickCount64));
        mini.PlayShape.Data = widget.PlayIcon.Data;
        mini.PrevSong.IsEnabled = mini.NextSong.IsEnabled = mini.ToggleSong.IsEnabled = true;
        mini.Range.Text = "1 – 5";
        mini.NextPage.IsEnabled = false;
        mini.Panel.UpdateLayout();
        Checks.RenderFor(150);
        Render(mini.Panel, 530, 684, "dist/spotify.png");
        widget.ShowPlayback(new Playback(true, true, true, true, true, 0, 268, 84, Environment.TickCount64));
        Render(widget.Scene, 546, 48, "dist/spotify-widget.png");
        handler.liked = false;
        Click(mini.SaveSong);
        if (!handler.liked) throw new Exception("Favorite not saved");
        if (mini.SaveSong.ToolTip as string != "В любимых Spotify") throw new Exception("Save from mini");
        mini.Query.Text = "A&B";
        Click(mini.FindButton);
        Click(mini.FindAlbums);
        ChooseFirst();
        if (mini.Heading.Text != "Atlas") throw new Exception("Album");
        Click(mini.Back);
        mini.Query.Text = "FM-84";
        Click(mini.FindArtists);
        ChooseFirst();
        if (mini.ArtistName.Text != "FM-84" || mini.Items.Items.Count != 1) throw new Exception("Artist");
        Click(mini.PlayArtist);
        if (handler.playback?.Contains("spotify:artist:") != true) throw new Exception("Listen");
        Click(mini.ArtistSingles);
        if (((MusicRow)mini.Items.Items[0]).Name != "Single") throw new Exception("Singles");
        Click(mini.ArtistAlbums);
        ChooseFirst();
        ChooseFirst();
        if (handler.playback?.Contains("spotify:album:") != true) throw new Exception("Album context");
        Click(mini.Back);
        Click(mini.ArtistTracks);
        mini.Portrait.Source = art[2];
        mini.PlayerCover.Background = widget.Cover.Background;
        mini.Items.ItemsSource = names.Take(4).Select((title, i) => new MusicRow("track", Id, title, "FM-84", paths[(i + 1) % paths.Length], i)
        { Duration = Widget.Time(268 - i * 11) }).ToArray();
        mini.Range.Text = "1 – 4";
        Checks.RenderFor(80);
        Render(mini.Panel, 530, 684, "dist/spotify-artist.png");
        Click(mini.Back);
        if (((MusicRow)mini.Items.Items[0]).Kind != "artist") throw new Exception("Back to search");
        Click(mini.ReturnLibrary);
        if (mini.Heading.Text != "Любимые треки" || mini.Query.Text != "") throw new Exception("Library");
        session.Logout();
        Checks.RenderFor(120);
        Render(mini.Panel, 530, 684, "dist/spotify-login.png");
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
