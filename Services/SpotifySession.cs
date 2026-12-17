using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace MusHotbar;

internal sealed class SpotifyError(string message, int status = 0) : Exception(message)
{
    internal int Status => status;
}

internal sealed partial class SpotifySession : IDisposable
{
    static string FilePath => Path.Combine(Log.Home, "spotify.bin");
    readonly HttpClient http;
    readonly SemaphoreSlim mutex = new(1, 1);
    readonly CancellationTokenSource lifetime = new();
    readonly bool persistent;
    string access = "", refresh = "";
    DateTimeOffset expires, nextRequest;
    int version;
    internal string ClientId { get; private set; } = "";
    internal bool Connected => refresh.Length > 0;
    internal event Action? Changed;

    public SpotifySession(HttpMessageHandler? testHandler = null)
    {
        persistent = testHandler == null;
        http = new HttpClient(testHandler ?? new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15) };
        if (!persistent)
        {
            access = refresh = "test";
            expires = DateTimeOffset.UtcNow.AddHours(1);
            return;
        }
        try
        {
            if (!File.Exists(FilePath)) return;
            var raw = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            var pair = JsonSerializer.Deserialize<string[]>(raw);
            if (pair is [string id, string token]) { ClientId = id; refresh = token; }
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    async Task Exchange(string id, Dictionary<string, string> values, CancellationToken ct)
    {
        int requestVersion = version;
        values["client_id"] = id;
        using var form = new FormUrlEncodedContent(values);
        using var response = await http.PostAsync("https://accounts.spotify.com/api/token", form, ct);
        ct.ThrowIfCancellationRequested();
        if (requestVersion != version) throw new OperationCanceledException();
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized && Connected) Logout();
            throw new SpotifyError("Не удалось обновить доступ. Проверьте Client ID и подключитесь заново.");
        }
        var result = await response.Content.ReadFromJson(ct);
        var next = result.TryGetProperty("refresh_token", out var field) ? field.GetString() : refresh;
        var bearer = result.GetProperty("access_token").GetString();
        if (string.IsNullOrEmpty(next) || string.IsNullOrEmpty(bearer)) throw new SpotifyError("Spotify не выдал токен доступа.");
        ct.ThrowIfCancellationRequested();
        if (requestVersion != version) throw new OperationCanceledException();
        if (persistent && next != refresh)
        {
            Directory.CreateDirectory(Log.Home);
            byte[] data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new[] { id, next }), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(FilePath + ".tmp", data);
            File.Move(FilePath + ".tmp", FilePath, true);
        }
        ClientId = id;
        access = bearer;
        refresh = next;
        expires = DateTimeOffset.UtcNow.AddSeconds(result.GetProperty("expires_in").GetInt32() - 60);
    }

    internal async Task<JsonElement> Request(string path, CancellationToken token, object? body = null, HttpMethod? method = null)
    {
        using var active = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        var ct = active.Token;
        int original = version;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (DateTimeOffset.UtcNow < nextRequest) throw new SpotifyError("Достигнут лимит Spotify. Попробуйте позже.", 429);
            await mutex.WaitAsync(ct);
            try
            {
                if (!Connected || version != original) throw new SpotifyError("Подключите Spotify.");
                if (DateTimeOffset.UtcNow >= expires)
                    await Exchange(ClientId, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct);
            }
            finally { mutex.Release(); }
            using var request = new HttpRequestMessage(method ?? HttpMethod.Get, "https://api.spotify.com/v1/" + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var reply = await http.SendAsync(request, ct);
            if (original != version) throw new OperationCanceledException();
            if (reply.StatusCode == HttpStatusCode.Unauthorized) { expires = default; continue; }
            if (reply.StatusCode == HttpStatusCode.TooManyRequests)
                nextRequest = DateTimeOffset.UtcNow.Add(reply.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
            if (!reply.IsSuccessStatusCode) throw new SpotifyError((int)reply.StatusCode switch
            {
                403 => "Нет доступа. Проверьте Premium и разрешения приложения.",
                404 when request.Method != HttpMethod.Get => "Откройте Spotify и включите любой трек на нужном устройстве.",
                404 => "Этот раздел недоступен через Spotify API.",
                429 => "Достигнут лимит Spotify. Попробуйте позже.",
                _ => $"Spotify вернул ошибку {(int)reply.StatusCode}."
            }, (int)reply.StatusCode);
            if (request.Method != HttpMethod.Get || reply.StatusCode == HttpStatusCode.NoContent) return default;
            return await reply.Content.ReadFromJson(ct);
        }
        throw new SpotifyError("Подключите Spotify заново.", 401);
    }

    internal void Logout()
    {
        if (persistent) File.Delete(FilePath);
        version++;
        refresh = access = "";
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        http.Dispose();
        lifetime.Dispose();
    }
}

internal static class SpotifyJson
{
    internal static async Task<JsonElement> ReadFromJson(this HttpContent content, CancellationToken ct)
        => JsonSerializer.Deserialize<JsonElement>(await content.ReadAsByteArrayAsync(ct));
    internal static JsonElement Field(this JsonElement item, string key)
        => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;
    internal static string Text(this JsonElement item, string key)
        => item.Field(key).ValueKind == JsonValueKind.String ? item.GetProperty(key).GetString() ?? "" : "";
    internal static IEnumerable<JsonElement> Rows(this JsonElement item)
        => item.ValueKind == JsonValueKind.Array ? item.EnumerateArray() : Enumerable.Empty<JsonElement>();
}
