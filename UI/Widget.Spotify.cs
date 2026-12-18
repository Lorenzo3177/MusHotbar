using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Media.Animation;

namespace MusHotbar;

public partial class Widget
{
    const int SpotifyKey = 0x4D48;
    const int HotkeyMessage = 0x0312;
    const uint ControlNoRepeat = 0x4002, Backslash = 0xDC;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    readonly SpotifySession spotify;
    SpotifyWindow? mini;
    CancellationTokenSource? inspect;
    Track shown = Track.Empty;
    CurrentTrack? current;
    bool saving;
    internal bool ShortcutBound { get; private set; }
    internal Media Player => media;
    internal Track DisplayedTrack => shown;

    void BindSpotifyKey()
    {
        ShortcutBound = RegisterHotKey(handle, SpotifyKey, ControlNoRepeat, Backslash);
        if (ShortcutBound) HwndSource.FromHwnd(handle)?.AddHook(OnShortcut);
    }

    IntPtr OnShortcut(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == HotkeyMessage && wParam == SpotifyKey && !closing)
        {
            handled = true;
            HandleShortcut();
        }
        return IntPtr.Zero;
    }

    internal void HandleShortcut()
    {
        if (RestoreCapsule()) return;
        if (mini?.IsActive == true) mini.Close();
        else ShowSpotify();
    }

    internal void ShowSpotify()
    {
        if (closing) return;
        if (mini == null)
        {
            mini = new SpotifyWindow(this, spotify);
            mini.Closed += (_, _) => mini = null;
            mini.Show();
        }
        if (mini.WindowState == WindowState.Minimized) mini.WindowState = WindowState.Normal;
        mini.Activate();
    }

    void StopSpotify()
    {
        if (ShortcutBound)
        {
            UnregisterHotKey(handle, SpotifyKey);
            ShortcutBound = false;
        }
        mini?.Close();
        inspect?.Cancel();
        inspect?.Dispose();
        spotify.Changed -= SyncSpotify;
        spotify.Dispose();
    }

    void UpdateHeart(string? hint = null)
    {
        bool liked = current?.Liked == true;
        HeartShape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, liked ? "Spectrum" : "NoFill");
        Heart.ToolTip = hint ?? (!spotify.Connected ? "Подключить Spotify" :
            liked ? "В любимых Spotify" : "Добавить в любимые Spotify");
        Heart.Opacity = saving ? .45 : 1;
    }

    async void SyncSpotify()
    {
        inspect?.Cancel();
        inspect?.Dispose();
        inspect = null;
        current = null;
        if (closing) return;
        var before = Heart.Visibility;
        var wasDj = DjLink.Visibility;
        Heart.Visibility = shown.IsSpotify ? Visibility.Visible : Visibility.Collapsed;
        DjLink.Visibility = Visibility.Collapsed;
        UpdateHeart();
        if (!capsule && expanded && (before != Heart.Visibility || wasDj == Visibility.Visible)) Position(true);
        if (!expanded || !shown.IsSpotify || !spotify.Connected) return;
        inspect = new();
        var ct = inspect.Token;
        try
        {
            UpdateHeart("Проверяю трек…");
            await Task.Delay(260, ct);
            var track = await spotify.Inspect(shown, ct);
            if (ct.IsCancellationRequested) return;
            current = track;
            UpdateHeart(track == null ? "Трек не совпадает с активным Spotify. Нажмите для проверки." : null);
            if (track?.Dj == true)
            {
                DjLink.Visibility = Visibility.Visible;
                if (!capsule) Position(true);
            }
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) UpdateHeart(SpotifySession.Explain(ex)); }
    }

    async void Favorite(object sender, RoutedEventArgs e)
    {
        if (!spotify.Connected) { ShowSpotify(); return; }
        if (saving || current?.Liked == true) return;
        var song = shown;
        saving = true;
        UpdateHeart("Сохраняю…");
        try
        {
            var match = current ?? await spotify.Inspect(song, CancellationToken.None);
            if (closing || !ReferenceEquals(song, shown)) return;
            if (match == null) throw new SpotifyError("Трек не совпадает с активным Spotify. Повторите после синхронизации.");
            inspect?.Cancel();
            if (!match.Liked) await spotify.SaveTrack(match.Uri, CancellationToken.None);
            if (closing || !ReferenceEquals(song, shown) || !spotify.Connected) return;
            current = match with { Liked = true };
            mini?.Saved(match.Uri);
            UpdateHeart();
            HeartShape.BeginAnimation(OpacityProperty, new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(280)));
        }
        catch (Exception ex)
        {
            if (!closing && ReferenceEquals(song, shown)) UpdateHeart(SpotifySession.Explain(ex));
        }
        finally { saving = false; Heart.Opacity = 1; }
    }

    internal void Saved(string uri)
    {
        if (current?.Uri != uri) return;
        current = current with { Liked = true };
        UpdateHeart();
    }

    void OpenDj(object sender, RoutedEventArgs e)
    {
        try { SpotifySession.OpenDj(); }
        catch (Exception ex) { DjLink.ToolTip = SpotifySession.Explain(ex); }
    }
}
