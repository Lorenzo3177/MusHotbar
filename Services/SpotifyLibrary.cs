using System.Threading;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusHotbar;

internal enum Shelf { Liked, Albums, Playlists, Search, Album, Playlist }
internal record Selection(Shelf Section, string Name, string Id = "", int Offset = 0);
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

    internal async Task<MusicPage> Browse(Selection query, CancellationToken ct)
    {
        if (query.Section is Shelf.Playlist or Shelf.Album && !ValidId(query.Id)) throw new SpotifyError("Неверная ссылка.");
        var route = query.Section switch
        {
            Shelf.Search => "search?type=track&q=" + Uri.EscapeDataString(query.Name) + "&limit=10",
            Shelf.Liked => "me/tracks?limit=30",
            Shelf.Albums => "me/albums?limit=30",
            Shelf.Playlists => "me/playlists?limit=30",
            Shelf.Album => $"albums/{query.Id}/tracks?limit=30",
            Shelf.Playlist => $"playlists/{query.Id}/items?limit=30",
            _ => throw new ArgumentOutOfRangeException()
        };
        var page = await Request(route + "&offset=" + query.Offset, ct);
        if (query.Section == Shelf.Search) page = page.Field("tracks");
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
            if (kind is not ("track" or "album" or "playlist") || !ValidId(data.Text("id"))) return null;
            var art = kind == "track" ? data.Field("album") : data;
            string? image = art.Field("images").Rows().Select(v => v.Text("url")).LastOrDefault(url =>
                Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme == "https" &&
                (address.Host.EndsWith(".scdn.co", StringComparison.Ordinal) || address.Host.EndsWith(".spotifycdn.com", StringComparison.Ordinal)));
            var sub = kind == "playlist" ? data.Field("owner").Text("display_name") : Artists(data);
            return new MusicRow(kind, data.Text("id"), data.Text("name"), sub, image, i + query.Offset)
            {
                Duration = data.Field("duration_ms").ValueKind == JsonValueKind.Number ?
                    Widget.Time(data.GetProperty("duration_ms").GetDouble() / 1000) : ""
            };
        }).OfType<MusicRow>().ToArray();
        return new(rows, entries.Length > 0 && page.Text("next") != "" ? query.Offset + entries.Length : null);
    }

    internal Task Play(MusicRow row, Selection query, CancellationToken ct)
    {
        if (row.Kind == "track" && query.Section is Shelf.Album or Shelf.Playlist)
        {
            var kind = query.Section == Shelf.Album ? "album" : "playlist";
            return Request("me/player/play", ct, new { context_uri = $"spotify:{kind}:{query.Id}", offset = new { position = row.Index } }, true);
        }
        return row.Kind == "track" ? Request("me/player/play", ct, new { uris = new[] { row.Uri } }, true) :
            Request("me/player/play", ct, new { context_uri = row.Uri }, true);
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
            try { await Request("me/player/play", ct, new { context_uri = DjUri }, true); return true; }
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
        var saved = await Request("me/library/contains?uris=" + Uri.EscapeDataString(uri), ct);
        return new(uri, saved.Rows().FirstOrDefault().ValueKind == JsonValueKind.True, result.Field("context").Text("uri") == DjUri);
    }

    internal Task SaveTrack(string uri, CancellationToken ct)
    {
        if (!uri.StartsWith("spotify:track:", StringComparison.Ordinal) || !ValidId(uri[14..]))
            throw new SpotifyError("Недоступный трек.");
        return Request("me/library?uris=" + Uri.EscapeDataString(uri), ct, put: true);
    }

    internal static string Explain(Exception e) => e switch
    {
        SpotifyError => e.Message,
        OperationCanceledException => "Время ожидания истекло. Попробуйте ещё раз.",
        System.ComponentModel.Win32Exception => "Не удалось открыть Spotify или браузер.",
        _ => "Не удалось подключиться к Spotify. Проверьте сеть и повторите попытку."
    };
}
