using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace MusHotbar;

internal enum Shelf { Liked, Albums, Playlists, Search, Album, Playlist, Artist }
internal enum Filter { Track, Artist, Album, Single }
internal record Selection(Shelf Section, string Name, string Id = "", int Offset = 0,
    Filter Filter = Filter.Track, MusicRow? Source = null)
{
    internal int PageSize => Section is Shelf.Search or Shelf.Artist ? 10 : 30;
}
internal record MusicRow(string Kind, string Id, string Name, string Detail, string? Picture, int Index)
{
    internal string Uri => $"spotify:{Kind}:{Id}";
    public string ActionText => Kind == "track" ? "Включить" : "Открыть";
    public string Duration { get; init; } = "";
    public string Glyph => Kind == "track" ? "▶" : "›";
}
internal record MusicPage(MusicRow[] Items, int? Next);
internal record CurrentTrack(string Uri, bool Liked, bool Dj);

internal sealed partial class SpotifySession
{
    internal const string DjId = "37i9dQZF1EYkqdzj48dyYq";
    internal const string DjUri = "spotify:playlist:" + DjId;
    static bool ValidId(string id) => Regex.IsMatch(id, @"\A[a-zA-Z0-9]{22}\z");
    static string Artists(JsonElement entry) => string.Join(", ", entry.Field("artists").Rows().Select(a => a.Text("name")));

    static string? ImageUrl(JsonElement item, bool portrait = false)
    {
        var images = item.Field("images").Rows().Select(v => v.Text("url")).Where(url =>
            Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme == "https" &&
            (address.Host.EndsWith(".scdn.co", StringComparison.Ordinal) || address.Host.EndsWith(".spotifycdn.com", StringComparison.Ordinal)));
        return portrait ? images.FirstOrDefault() : images.LastOrDefault();
    }

    static string Description(JsonElement data)
    {
        switch (data.Text("type"))
        {
            case "playlist": return data.Field("owner").Text("display_name");
            case "artist":
                var genres = data.Field("genres").Rows().Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString()).Take(2);
                return string.Join("  ·  ", new[] { "Исполнитель" }.Concat(genres));
            case "album":
                var type = data.Text("album_type") switch { "single" => "Сингл / EP", "compilation" => "Сборник", _ => "Альбом" };
                var date = data.Text("release_date");
                return string.Join("  ·  ", new[] { type, date.Length >= 4 ? date[..4] : "", Artists(data) }.Where(x => x.Length > 0));
            default: return Artists(data);
        }
    }

    internal async Task<MusicPage> Browse(Selection query, CancellationToken ct)
    {
        if (query.Section is Shelf.Playlist or Shelf.Album or Shelf.Artist && !ValidId(query.Id)) throw new SpotifyError("Неверная ссылка.");
        var filter = query.Filter.ToString().ToLowerInvariant();
        bool artistTracks = query.Section == Shelf.Artist && query.Filter == Filter.Track;
        bool search = query.Section == Shelf.Search || artistTracks;
        var term = artistTracks ? "artist:\"" + query.Name.Replace("\"", "") + "\"" : query.Name;
        var route = query.Section switch
        {
            _ when search => $"search?type={filter}&q={Uri.EscapeDataString(term)}&",
            Shelf.Artist => $"artists/{query.Id}/albums?include_groups={filter}&",
            Shelf.Liked => "me/tracks?",
            Shelf.Albums => "me/albums?",
            Shelf.Playlists => "me/playlists?",
            Shelf.Album => $"albums/{query.Id}/tracks?",
            Shelf.Playlist => $"playlists/{query.Id}/items?",
            _ => throw new ArgumentOutOfRangeException()
        };
        var page = await Request($"{route}limit={query.PageSize}&offset={query.Offset}", ct);
        if (search) page = page.Field(filter + "s");
        var entries = page.Field("items").Rows().ToArray();
        var rows = entries.Select((row, i) =>
        {
            var data = query.Section switch
            {
                Shelf.Liked => row.Field("track"),
                Shelf.Albums => row.Field("album"),
                Shelf.Playlist => row.Field("item").ValueKind == JsonValueKind.Object ? row.Field("item") : row.Field("track"),
                _ => row
            };
            var kind = data.Text("type");
            if (kind is not ("track" or "album" or "playlist" or "artist") || !ValidId(data.Text("id"))) return null;
            if (artistTracks && !data.Field("artists").Rows().Any(a => a.Text("id") == query.Id)) return null;
            var art = kind == "track" ? data.Field("album") : data;
            var image = ImageUrl(art, kind == "artist") ?? (query.Section == Shelf.Album ? query.Source?.Picture : null);
            return new MusicRow(kind, data.Text("id"), data.Text("name"), Description(data), image, i + query.Offset)
            {
                Duration = data.Field("duration_ms").ValueKind == JsonValueKind.Number ?
                    Widget.Time(data.GetProperty("duration_ms").GetDouble() / 1000) : ""
            };
        }).OfType<MusicRow>().ToArray();
        var next = query.Offset + entries.Length;
        bool atLimit = search && next > 1000;
        return new(rows, !atLimit && entries.Length > 0 && page.Text("next") != "" ? next : null);
    }

    internal Task Play(MusicRow row, Selection query, CancellationToken ct, MusicRow[]? page = null)
    {
        if (row.Kind == "track" && query.Section is Shelf.Album or Shelf.Playlist)
        {
            var kind = query.Section == Shelf.Album ? "album" : "playlist";
            return Request("me/player/play", ct, new { context_uri = $"spotify:{kind}:{query.Id}", offset = new { position = row.Index } }, HttpMethod.Put);
        }
        if (row.Kind != "track") return Request("me/player/play", ct, new { context_uri = row.Uri }, HttpMethod.Put);
        var uris = page?.SkipWhile(item => item != row).Where(item => item.Kind == "track").Select(item => item.Uri).ToArray();
        return Request("me/player/play", ct, new { uris = uris is { Length: > 0 } ? uris : new[] { row.Uri } }, HttpMethod.Put);
    }

    internal static void OpenDj()
    {
        try { Open(DjUri); }
        catch (System.ComponentModel.Win32Exception) { Open("https://open.spotify.com/playlist/" + DjId); }
    }

    internal async Task<bool> StartDj(CancellationToken ct)
    {
        if (Connected)
        {
            try { await Request("me/player/play", ct, new { context_uri = DjUri }, HttpMethod.Put); return true; }
            catch (SpotifyError e) when (e.Status is 400 or 403 or 404 or 502) { }
        }
        ct.ThrowIfCancellationRequested();
        OpenDj();
        return false;
    }

    // Only use the account's current URI if the Windows media session agrees.
    internal static bool Matches(Track song, JsonElement track)
    {
        static string Normal(string text) => Regex.Replace(text.Trim().Normalize().ToUpperInvariant(), @"\s+", " ");
        if (track.Text("type") != "track" || !ValidId(track.Text("id")) ||
            Normal(song.Title) != Normal(track.Text("name"))) return false;
        var artist = Normal(song.Artist);
        return track.Field("artists").Rows().Select(v => Normal(v.Text("name")))
            .Any(name => name.Length > 0 && (artist == name || artist.StartsWith(name + ", ") || artist.StartsWith(name + "; ")));
    }

    internal async Task<CurrentTrack?> Inspect(Track song, CancellationToken ct)
    {
        var result = await Request("me/player/currently-playing", ct);
        var item = result.Field("item");
        if (!Matches(song, item)) return null;
        string uri = "spotify:track:" + item.Text("id");
        return new(uri, await IsSaved(uri, ct), result.Field("context").Text("uri") == DjUri);
    }

    internal async Task<bool> IsSaved(string uri, CancellationToken ct)
    {
        var saved = await Request("me/library/contains?uris=" + Uri.EscapeDataString(uri), ct);
        return saved.Rows().FirstOrDefault().ValueKind == JsonValueKind.True;
    }

    internal Task SaveTrack(string uri, CancellationToken ct)
    {
        if (!uri.StartsWith("spotify:track:", StringComparison.Ordinal) || !ValidId(uri[14..]))
            throw new SpotifyError("Недоступный трек.");
        return Request("me/library?uris=" + Uri.EscapeDataString(uri), ct, method: HttpMethod.Put);
    }

    internal static string Explain(Exception e) => e switch
    {
        SpotifyError => e.Message,
        OperationCanceledException => "Время ожидания истекло. Попробуйте ещё раз.",
        System.ComponentModel.Win32Exception => "Не удалось открыть Spotify или браузер.",
        _ => "Не удалось подключиться к Spotify. Проверьте сеть и повторите попытку."
    };
}
