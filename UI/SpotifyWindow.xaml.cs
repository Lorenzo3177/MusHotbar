using System.Collections.Generic;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Input;

namespace MusHotbar;

internal partial class SpotifyWindow : Window
{
    readonly SpotifySession spotify;
    readonly Widget widget;
    readonly CancellationTokenSource life = new();
    readonly Stack<Selection> history = new();
    CancellationTokenSource? loading;
    Selection selection = new(Shelf.Liked, "Любимые треки");
    int? more;

    internal SpotifyWindow(Widget widget, SpotifySession session)
    {
        this.widget = widget;
        spotify = session;
        InitializeComponent();
        Resources.MergedDictionaries.Add(widget.Resources);
        MaxHeight = Math.Max(390, SystemParameters.WorkArea.Height - 20);
        RedirectUri.Text = SpotifySession.Redirect;
        IdBox.Text = spotify.ClientId;
        Loaded += (_, _) => ConnectionChanged();
        spotify.Changed += ConnectionChanged;
        widget.Player.Changed += ShowPlayer;
        widget.Player.TrackChanged += ShowPlayer;
        Closed += (_, _) =>
        {
            widget.Player.Changed -= ShowPlayer;
            widget.Player.TrackChanged -= ShowPlayer;
            spotify.Changed -= ConnectionChanged;
            life.Cancel();
            loading?.Dispose();
            life.Dispose();
        };
    }

    void ConnectionChanged()
    {
        loading?.Cancel();
        history.Clear();
        Items.ItemsSource = null;
        Query.Clear();
        Status.Text = "";
        Setup.Visibility = spotify.Connected ? Visibility.Collapsed : Visibility.Visible;
        Library.Visibility = LogoutButton.Visibility = spotify.Connected ? Visibility.Visible : Visibility.Collapsed;
        ShowPlayer();
        if (spotify.Connected)
        {
            Query.Focus();
            Load(new(Shelf.Liked, "Любимые треки"));
        }
    }

    void ShowPlayer()
    {
        var song = widget.DisplayedTrack;
        PlayerBar.Visibility = spotify.Connected && song.IsSpotify ? Visibility.Visible : Visibility.Collapsed;
        if (PlayerBar.Visibility != Visibility.Visible) return;
        PlayerTitle.Text = song.Title;
        PlayerArtist.Text = song.Artist;
        PlayerCover.Background = widget.Cover.Background;
        ToggleSong.ToolTip = widget.Play.ToolTip;
        PlayShape.Data = widget.PlayIcon.Data;
        PrevSong.IsEnabled = widget.Prev.IsEnabled;
        ToggleSong.IsEnabled = widget.Play.IsEnabled;
        NextSong.IsEnabled = widget.Next.IsEnabled;
    }

    async void Transport(object sender, RoutedEventArgs e)
    {
        if (widget.Player.Song.IsSpotify) await widget.Player.Send((string)((Button)sender).Tag);
    }

    void Dashboard(object sender, RoutedEventArgs e)
    {
        try { SpotifySession.Open("https://developer.spotify.com/dashboard"); }
        catch (Exception ex) { Status.Text = SpotifySession.Explain(ex); }
    }

    void CopyUri(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(SpotifySession.Redirect); Status.Text = "Адрес скопирован."; }
        catch (Exception) { RedirectUri.SelectAll(); RedirectUri.Focus(); Status.Text = "Скопируйте адрес вручную."; }
    }

    async void Login(object sender, RoutedEventArgs e)
    {
        LoginButton.IsEnabled = false;
        Status.Text = "Завершите вход в браузере. Чтобы отменить, закройте окно.";
        try { await spotify.Login(IdBox.Text.Trim(), life.Token); }
        catch (Exception ex) { Status.Text = SpotifySession.Explain(ex); }
        finally { LoginButton.IsEnabled = true; }
    }

    void Logout(object sender, RoutedEventArgs e)
    {
        try { spotify.Logout(); }
        catch (Exception ex) { Log.Error(ex); Status.Text = "Не удалось удалить локальные данные входа."; }
    }

    void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Query.Focus(); Query.SelectAll(); e.Handled = true; }
    }
    void Dismiss(object sender, RoutedEventArgs e) => Close();
    void Typed(object sender, TextChangedEventArgs e) => Placeholder.Visibility = Query.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
    void SearchKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Search(sender, e); } }
    void Search(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Query.Text)) { Query.Focus(); return; }
        history.Clear();
        Load(new(Shelf.Search, Query.Text.Trim()));
    }
    void SwitchShelf(object sender, RoutedEventArgs e)
    {
        Query.Clear();
        history.Clear();
        var section = Enum.Parse<Shelf>((string)((Button)sender).Tag);
        Load(new(section, section switch { Shelf.Liked => "Любимые треки", Shelf.Albums => "Сохранённые альбомы", _ => "Мои плейлисты" }));
    }

    void GoBack(object sender, RoutedEventArgs e)
    {
        if (history.TryPop(out var previous)) Load(previous);
    }
    internal void RefreshLiked()
    {
        if (spotify.Connected && selection.Section == Shelf.Liked) Load(selection);
    }
    void Previous(object sender, RoutedEventArgs e) => Load(selection with { Offset = Math.Max(0, selection.Offset - (selection.Section == Shelf.Search ? 10 : 30)) });
    void Next(object sender, RoutedEventArgs e) { if (more is int index) Load(selection with { Offset = index }); }

    async void Load(Selection page)
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        var ct = loading.Token;
        selection = page;
        var section = page.Section;
        Heading.Text = section == Shelf.Search ? $"Поиск · {page.Name}" : page.Name;
        Back.Visibility = history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlayAll.Visibility = section is Shelf.Album or Shelf.Playlist ? Visibility.Visible : Visibility.Collapsed;
        foreach (var tab in new[] { Liked, Albums, Playlists })
        {
            bool selected = tab.Tag.ToString() == section.ToString() || (section == Shelf.Album && tab == Albums)
                || (section == Shelf.Playlist && tab == Playlists);
            tab.SetResourceReference(BackgroundProperty, selected ? "Over" : "EmptyButton");
            tab.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
        Scroll.ScrollToTop();
        Items.ItemsSource = null;
        more = null;
        PrevPage.IsEnabled = page.Offset > 0;
        NextPage.IsEnabled = false;
        Range.Text = "";
        Status.Text = "Загрузка…";
        try
        {
            var result = await spotify.Browse(page, ct);
            if (ct.IsCancellationRequested) return;
            Items.ItemsSource = result.Items;
            more = result.Next;
            NextPage.IsEnabled = more.HasValue;
            if (result.Items.Length > 0)
                Range.Text = $"{result.Items.First().Index + 1} – {result.Items.Last().Index + 1}";
            Status.Text = result.Items.Length == 0 ? "Доступных треков или подборок нет." : "";
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Status.Text = SpotifySession.Explain(ex); }
    }

    void Choose(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not MusicRow entry) return;
        if (entry.Kind == "track") { Play(entry); return; }
        if (entry.Id == SpotifySession.DjId) { StartDj(Dj, e); return; }
        history.Push(selection);
        Load(new(entry.Kind == "album" ? Shelf.Album : Shelf.Playlist, entry.Name, entry.Id));
    }
    void PlayCollection(object sender, RoutedEventArgs e) =>
        Play(new(selection.Section == Shelf.Album ? "album" : "playlist", selection.Id, selection.Name, "", null, 0));

    async void Play(MusicRow row)
    {
        if (loading == null) return;
        var ct = loading.Token;
        try
        {
            Status.Text = "Запуск…";
            await spotify.Play(row, selection, ct);
            if (!ct.IsCancellationRequested) Status.Text = "▶  " + row.Name;
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Status.Text = SpotifySession.Explain(ex); }
    }

    async void StartDj(object sender, RoutedEventArgs e)
    {
        Dj.IsEnabled = false;
        try
        {
            var direct = await spotify.StartDj(life.Token);
            Status.Text = direct ? "Запрос на запуск AI DJ отправлен." : "Открыл DJ в Spotify. При необходимости нажмите Play в клиенте.";
        }
        catch (Exception ex) { Status.Text = SpotifySession.Explain(ex); }
        finally { Dj.IsEnabled = true; }
    }
}
