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
    Selection libraryPage = new(Shelf.Liked, "Любимые треки");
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
        InitializePlayer();
        Closed += (_, _) =>
        {
            StopPlayer();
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
        ResetPlayer();
        if (spotify.Connected)
        {
            Query.Focus();
            Load(new(Shelf.Liked, "Любимые треки"));
        }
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
        var filter = selection.Section == Shelf.Search ? selection.Filter : Filter.Track;
        Load(new(Shelf.Search, Query.Text.Trim(), Filter: filter));
    }

    void ChangeFilter(object sender, RoutedEventArgs e)
    {
        var filter = Enum.Parse<Filter>((string)((Button)sender).Tag);
        var term = selection.Section == Shelf.Search ? Query.Text.Trim() : selection.Name;
        if (term.Length == 0) { Query.Focus(); return; }
        Load(selection with { Name = term, Filter = filter, Offset = 0 });
    }

    void OpenArtist(object sender, RoutedEventArgs e)
    {
        try { SpotifySession.Open("https://open.spotify.com/artist/" + selection.Id); }
        catch (Exception ex) { Status.Text = SpotifySession.Explain(ex); }
    }
    void SwitchShelf(object sender, RoutedEventArgs e)
    {
        Query.Clear();
        history.Clear();
        var section = Enum.Parse<Shelf>((string)((Button)sender).Tag);
        Load(new(section, section switch { Shelf.Liked => "Любимые треки", Shelf.Albums => "Сохранённые альбомы", _ => "Мои плейлисты" }));
    }

    void ReturnToLibrary(object sender, RoutedEventArgs e)
    {
        Query.Clear();
        history.Clear();
        Load(libraryPage);
    }

    void GoBack(object sender, RoutedEventArgs e)
    {
        if (history.TryPop(out var previous)) Load(previous);
    }
    internal void RefreshLiked()
    {
        if (spotify.Connected && selection.Section == Shelf.Liked) Load(selection);
    }
    void Previous(object sender, RoutedEventArgs e) => Load(selection with { Offset = Math.Max(0, selection.Offset - selection.PageSize) });
    void Next(object sender, RoutedEventArgs e) { if (more is int index) Load(selection with { Offset = index }); }

    static void Highlight(Button tab, bool selected)
    {
        tab.SetResourceReference(BackgroundProperty, selected ? "Over" : "EmptyButton");
        tab.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
    }

    void ShowPage(Selection page)
    {
        var section = page.Section;
        bool search = section == Shelf.Search, artist = section == Shelf.Artist;
        if (search && Query.Text.Trim() != page.Name) Query.Text = page.Name;
        Back.Content = artist ? "‹   К результатам поиска" : "‹";
        Back.FontSize = artist ? 13 : 19;
        Heading.Text = page.Name;
        Heading.Visibility = search || artist ? Visibility.Collapsed : Visibility.Visible;
        SearchFilters.Visibility = search ? Visibility.Visible : Visibility.Collapsed;
        ArtistPage.Visibility = artist ? Visibility.Visible : Visibility.Collapsed;
        Shelves.Visibility = artist || search ? Visibility.Collapsed : Visibility.Visible;
        Navigation.Margin = new Thickness(0, artist || search ? 8 : 0, 0, 6);
        ArtistPage.DataContext = artist ? page.Source : null;
        Initial.Text = artist && page.Name.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(page.Name) : "";
        Back.Visibility = history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlayAll.Visibility = section is Shelf.Album or Shelf.Playlist ? Visibility.Visible : Visibility.Collapsed;
        foreach (var tab in new[] { Liked, Albums, Playlists })
            Highlight(tab, tab.Tag.ToString() == section.ToString() || (section == Shelf.Album && tab == Albums)
                || (section == Shelf.Playlist && tab == Playlists));
        foreach (var tab in new[] { FindTracks, FindArtists, FindAlbums, ArtistTracks, ArtistAlbums, ArtistSingles })
            Highlight(tab, tab.Tag.ToString() == page.Filter.ToString());
    }

    async void Load(Selection page)
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        var ct = loading.Token;
        selection = page;
        if (page.Section is Shelf.Liked or Shelf.Playlists or Shelf.Albums) libraryPage = page;
        ShowPage(page);
        Scroll.ScrollToTop();
        Items.ItemsSource = null;
        more = null;
        PrevPage.IsEnabled = page.Offset > 0;
        Pager.Visibility = page.Offset > 0 ? Visibility.Visible : Visibility.Collapsed;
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
            if (more.HasValue) Pager.Visibility = Visibility.Visible;
            if (result.Items.Length > 0)
                Range.Text = $"{result.Items.First().Index + 1} – {result.Items.Last().Index + 1}";
            Status.Text = result.Items.Length == 0 ? "Ничего не найдено." : "";
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Status.Text = SpotifySession.Explain(ex); }
    }

    void Choose(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not MusicRow entry) return;
        if (entry.Kind == "track") { Play(entry); return; }
        if (entry.Id == SpotifySession.DjId) { StartDj(Dj, e); return; }
        history.Push(selection);
        var section = entry.Kind switch { "artist" => Shelf.Artist, "album" => Shelf.Album, _ => Shelf.Playlist };
        Load(new(section, entry.Name, entry.Id, Source: entry));
    }
    void PlayCollection(object sender, RoutedEventArgs e)
    {
        if (selection.Source is { } source) Play(source);
    }

    async void Play(MusicRow row)
    {
        if (playerSession == null) return;
        var ct = playerSession.Token;
        var origin = selection;
        try
        {
            Status.Text = "Запуск…";
            await spotify.Play(row, origin, ct, Items.ItemsSource as MusicRow[]);
            ScheduleRefresh();
            if (!ct.IsCancellationRequested && ReferenceEquals(origin, selection)) Status.Text = "";
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) Status.Text = SpotifySession.Explain(ex); }
    }

    async void StartDj(object sender, RoutedEventArgs e)
    {
        Dj.IsEnabled = false;
        try
        {
            var direct = await spotify.StartDj(life.Token);
            if (direct) ScheduleRefresh();
            Status.Text = direct ? "Запрос на запуск AI DJ отправлен." : "Открыл DJ в Spotify. При необходимости нажмите Play в клиенте.";
        }
        catch (Exception ex) { Status.Text = SpotifySession.Explain(ex); }
        finally { Dj.IsEnabled = true; }
    }
}
