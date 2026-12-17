using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MusHotbar;

internal sealed partial class SpotifySession
{
    internal const string Redirect = "http://127.0.0.1:8888/callback";
    const string Scopes = "user-library-read user-library-modify playlist-read-private playlist-read-collaborative user-read-playback-state user-modify-playback-state";
    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string RandomValue() => Base64Url(RandomNumberGenerator.GetBytes(48));
    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    internal static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

    internal async Task Login(string id, CancellationToken token)
    {
        if (!Regex.IsMatch(id, @"\A[a-zA-Z0-9]{32}\z")) throw new SpotifyError("Проверьте Client ID. В нём должно быть 32 символа.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        var state = RandomValue();
        var verifier = RandomValue();
        using var listener = new TcpListener(IPAddress.Loopback, 8888);
        listener.ExclusiveAddressUse = true;
        try { listener.Start(4); }
        catch (SocketException) { throw new SpotifyError("Порт 8888 занят. Освободите его и повторите вход."); }
        Open("https://accounts.spotify.com/authorize?response_type=code&client_id=" + id +
            "&redirect_uri=" + Uri.EscapeDataString(Redirect) + "&scope=" + Uri.EscapeDataString(Scopes) +
            "&code_challenge_method=S256&code_challenge=" + Challenge(verifier) + "&state=" + state);
        string code = await ReceiveCode(listener, state, timeout.Token);
        listener.Stop();
        await Exchange(id, new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = Redirect,
            ["code_verifier"] = verifier
        }, timeout.Token);
        Changed?.Invoke();
    }

    internal static async Task<string> ReceiveCode(TcpListener listener, string state, CancellationToken token)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(3000);
            using var stream = client.GetStream();
            try
            {
                var buffer = new byte[16384];
                int n = 0;
                while (n < buffer.Length)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(n), deadline.Token);
                    if (read == 0) break;
                    n += read;
                    if (buffer.AsSpan(0, n).IndexOf("\r\n\r\n"u8) >= 0) break;
                }
                var header = Encoding.ASCII.GetString(buffer, 0, n).Split("\r\n");
                var first = header[0].Split(' ');
                if (first.Length != 3 || first[0] != "GET" || !first[1].StartsWith("/callback?", StringComparison.Ordinal)
                    || !header.Contains("Host: " + listener.LocalEndpoint, StringComparer.OrdinalIgnoreCase)) continue;
                var args = System.Web.HttpUtility.ParseQueryString(first[1][10..]);
                if (args["state"] != state) continue;
                bool success = !string.IsNullOrEmpty(args["code"]) && args["error"] == null;
                var message = success ? "Вернитесь в MusHotbar для завершения входа." : "Вход отменён.";
                var response = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\n" +
                    "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n" + message);
                await stream.WriteAsync(response, deadline.Token);
                if (!success) throw new SpotifyError("Вы отменили вход в Spotify.");
                return args["code"]!;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (IOException) { }
        }
    }
}
