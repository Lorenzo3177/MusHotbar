using System.Net.Http;
using System.Text.Json;
using System.Threading;

namespace MusHotbar;

internal record SpotifyPlayback(string Id, string Title, string Artist, string? Picture, string Device, Playback State);

internal sealed partial class SpotifySession
{
    internal async Task<SpotifyPlayback?> ReadPlayer(CancellationToken ct)
    {
        var result = await Request("me/player", ct);
        var item = result.Field("item");
        if (item.Text("type") != "track") return null;
        var device = result.Field("device");
        var limits = result.Field("actions").Field("disallows");
        bool Allowed(string key) => device.Field("is_restricted").ValueKind != JsonValueKind.True &&
            limits.Field(key).ValueKind != JsonValueKind.True;
        bool playing = result.Field("is_playing").ValueKind == JsonValueKind.True;
        static double Seconds(JsonElement value) => value.ValueKind == JsonValueKind.Number ? Math.Max(0, value.GetDouble() / 1000) : 0;
        var length = Seconds(item.Field("duration_ms"));
        var state = new Playback(playing, Allowed("skipping_prev"), Allowed(playing ? "pausing" : "resuming"),
            Allowed("skipping_next"), length > 0 && Allowed("seeking"), 0, length,
            Seconds(result.Field("progress_ms")), Environment.TickCount64);
        return new(item.Text("id"), item.Text("name"), Artists(item), ImageUrl(item.Field("album")), device.Text("name"), state);
    }

    internal Task Control(string command, Playback state, double fraction, CancellationToken ct)
    {
        string action = command switch
        {
            "toggle" => state.Playing ? "pause" : "play",
            "prev" => "previous",
            "next" => "next",
            "seek" when state.Length > 0 => "seek?position_ms=" +
                Math.Clamp((long)(fraction * state.Length * 1000), 0, Math.Max(0, (long)(state.Length * 1000) - 1)),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        return Request("me/player/" + action, ct, method: action is "previous" or "next" ? HttpMethod.Post : HttpMethod.Put);
    }
}
