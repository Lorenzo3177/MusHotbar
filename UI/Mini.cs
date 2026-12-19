using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using static MusHotbar.Paint;

namespace MusHotbar;

internal sealed class Mini : PanelWindow
{
    readonly SpotifySession spotify;
    readonly TextBox query = new() { Watermark = "Трек, исполнитель или альбом", CornerRadius = new(12) };
    readonly StackPanel tabs = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    readonly StackPanel items = new() { Spacing = 4 };
    readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly Stack<Selection> history = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly TextBlock pageName = Label("", 16, true);
    readonly StackPanel player = new() { Spacing = 6, Margin = new(0, 8, 0, 0) };
    readonly TextBlock now = Label("", 14, true), details = Label("", 12);
    readonly Button toggle, heart;
    readonly Slider slider = new() { Minimum = 0, Maximum = 1, Height = 20 };
    readonly Border cover = Thumb(42);
    readonly Button back, previous, next;
    readonly SemaphoreSlim downloads = new(4);
    CancellationTokenSource? loading;
    Selection selection = new(Shelf.Liked, "Любимые");
    MusicRow[] rows = [];
    SpotifyPlayback? playing;
    int? more;
    bool reading, dragging;
    readonly List<Bitmap> images = new();
    Bitmap? playerImage;
    static Border Thumb(int size) => new() { Width = size, Height = size, CornerRadius = new(size / 5d), ClipToBounds = true, Margin = new(0, 0, 11, 0) };
    public Mini(App app) : base(app, "MusHotbar   /   Spotify", 556, 710)
    {
        spotify = app.Spotify;
        var search = ButtonFor("Найти", Search);
        search.Margin = new(6, 0, 0, 0);
        Head.Children.Add(End(query, search));
        query.KeyDown += (_, e) => { if (e.Key == Key.Enter) Search(); };
        KeyDown += (_, e) => { if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { query.Focus(); query.SelectAll(); } };
        Head.Children.Add(Row(
            ButtonFor("Любимые", () => Go(new(Shelf.Liked, "Любимые"))),
            ButtonFor("Альбомы", () => Go(new(Shelf.Albums, "Альбомы"))),
            ButtonFor("Плейлисты", () => Go(new(Shelf.Playlists, "Плейлисты"))),
            ButtonFor("AI DJ", () => Run(async () => { await spotify.StartDj(Life.Token); })),
            ButtonFor("Выйти", () => spotify.Logout())));
        Head.Children.Add(tabs);
        back = ButtonFor("←", () => { if (history.TryPop(out var entry)) Load(entry); });
        previous = ButtonFor("‹", () => Load(selection with { Offset = Math.Max(0, selection.Offset - selection.PageSize) }));
        next = ButtonFor("›", () => { if (more is int offset) Load(selection with { Offset = offset }); });
        Head.Children.Add(End(pageName, Row(back, previous, next)));
        toggle = ButtonFor("▶", () => Control("toggle"));
        heart = ButtonFor("♡", Save);
        var track = new DockPanel();
        track.Children.Add(cover);
        track.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { now, details } });
        player.Children.Add(End(track, Row(ButtonFor("◀", () => Control("prev")), toggle, ButtonFor("▶", () => Control("next")), heart)));
        player.Children.Add(slider);
        slider.AddHandler(PointerPressedEvent, (_, _) => dragging = true, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        slider.AddHandler(PointerReleasedEvent, (_, _) => { if (dragging) { dragging = false; Control("seek"); } },
            Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        DockPanel.SetDock(player, Dock.Bottom);
        Body.Children.Add(player);
        scroll.Content = items;
        Body.Children.Add(scroll);
        timer.Tick += (_, _) => Refresh();
        spotify.Changed += Connected;
        Closed += (_, _) =>
        {
            timer.Stop();
            spotify.Changed -= Connected;
            loading?.Cancel();
            ClearItems();
            playerImage?.Dispose();
        };
        Opened += (_, _) => Connected();
    }

    void ClearItems()
    {
        items.Children.Clear();
        foreach (var img in images) img.Dispose();
        images.Clear();
    }

    void Connected()
    {
        timer.Stop();
        loading?.Cancel();
        history.Clear();
        ClearItems();
        playing = null;
        player.IsVisible = false;
        query.Text = "";
        Status.Text = "";
        foreach (var control in Head.Children.Skip(1)) control.IsVisible = spotify.Connected;
        if (spotify.Connected)
        {
            if (!spotify.SavedInKeyring) Status.Text = "Связка ключей недоступна. Вход сохранён до выхода.";
            Load(new(Shelf.Liked, "Любимые"));
            timer.Start();
            Refresh();
            query.Focus();
            return;
        }
        var input = new TextBox { Watermark = "Client ID", Text = spotify.ClientId, CornerRadius = new(12) };
        var intro = Label("Используйте личное приложение в Spotify Developer Dashboard. Добавьте адрес возврата в Redirect URIs и укажите Client ID. Для управления нужен Premium и активный плеер Spotify Connect.", 14);
        intro.TextWrapping = TextWrapping.Wrap;
        var copy = new TextBox { Text = SpotifySession.Redirect, IsReadOnly = true, CornerRadius = new(12) };
        var login = ButtonFor("Войти через Spotify", () => { });
        login.Click += async (_, _) =>
        {
            login.IsEnabled = false;
            Status.Text = "Завершите вход в браузере.";
            try { await spotify.Login(input.Text?.Trim() ?? "", Life.Token); }
            catch (Exception e) { Status.Text = SpotifySession.Explain(e); }
            finally { login.IsEnabled = true; }
        };
        items.Children.Add(new StackPanel
        {
            Spacing = 14,
            Margin = new(0, 18),
            Children ={
            Label("Подключите Spotify",24,true),intro,
            ButtonFor("Открыть Dashboard",()=>Run(()=>{SpotifySession.Open("https://developer.spotify.com/dashboard");return Task.CompletedTask;})),
            Label("Адрес возврата",13,true),copy,input,login
        }
        });
    }

    void Search()
    {
        string term = query.Text?.Trim() ?? "";
        if (term.Length > 0) Go(new(Shelf.Search, term));
    }

    void Go(Selection target)
    {
        if (target != selection) history.Push(selection);
        Load(target);
    }

    async void Load(Selection target)
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = CancellationTokenSource.CreateLinkedTokenSource(Life.Token);
        var ct = loading.Token;
        selection = target;
        ClearItems();
        scroll.Offset = default;
        tabs.Children.Clear();
        void Tab(string title, Filter filter)
        {
            var b = ButtonFor(title, () => Load(target with { Filter = filter, Offset = 0 }));
            if (target.Filter == filter) b.Background = Ink(Colors.Pressed);
            tabs.Children.Add(b);
        }
        if (target.Section is Shelf.Search or Shelf.Artist)
        {
            Tab("Треки", Filter.Track);
            if (target.Section == Shelf.Search) Tab("Исполнители", Filter.Artist);
            Tab("Альбомы", Filter.Album);
            if (target.Section == Shelf.Artist) Tab("Синглы", Filter.Single);
        }
        tabs.IsVisible = tabs.Children.Count != 0;
        if (target.Source is { } source)
        {
            var image = Thumb(72);
            if (source.Kind == "artist") image.CornerRadius = new(36);
            var view = new DockPanel();
            view.Children.Add(image);
            view.Children.Add(End(new StackPanel
            {
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children ={
                Label(source.Name,19,true),Label(source.Detail,12)}
            },
                ButtonFor("Слушать", () => Run(() => spotify.Play(source, target, Life.Token)))));
            items.Children.Add(new Border { Background = Ink(Colors.Hover), Padding = new(12), CornerRadius = new(17), Child = view });
            Fill(image, source.Picture, ct);
        }
        pageName.Text = "Загрузка…";
        back.IsEnabled = history.Count != 0;
        next.IsEnabled = previous.IsEnabled = false;
        try
        {
            var page = await spotify.Browse(target, ct);
            if (ct.IsCancellationRequested) return;
            rows = page.Items;
            more = page.Next;
            previous.IsEnabled = target.Offset > 0;
            next.IsEnabled = more != null;
            pageName.Text = target.Name + (target.Offset > 0 ? $"  ·  {target.Offset + 1}–{target.Offset + rows.Length}" : "");
            if (rows.Length == 0) items.Children.Add(Label("Здесь пока нет результатов"));
            foreach (var row in rows)
            {
                var image = Thumb(40);
                if (row.Kind == "artist") image.CornerRadius = new(20);
                var view = new DockPanel();
                view.Children.Add(image);
                view.Children.Add(End(new StackPanel
                {
                    Spacing = 2,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { Label(row.Name, 14, true), Label(row.Detail, 12) }
                }, Label(row.Duration + "   " + row.Glyph, 12)));
                var b = ButtonFor("", () => Choose(row));
                b.Background = Brushes.Transparent;
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Content = view;
                items.Children.Add(b);
                Fill(image, row.Picture, ct);
            }
        }
        catch (Exception e) { if (!ct.IsCancellationRequested) pageName.Text = SpotifySession.Explain(e); }
    }

    async void Fill(Border tile, string? url, CancellationToken ct)
    {
        tile.Background = Ink(Colors.Hover);
        try { await downloads.WaitAsync(ct); }
        catch (OperationCanceledException) { return; }
        try
        {
            var (art, _) = await Covers.Load(url, ct);
            if (art == null) return;
            if (ct.IsCancellationRequested) { art.Dispose(); return; }
            images.Add(art);
            tile.Background = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
        }
        finally { downloads.Release(); }
    }

    void Choose(MusicRow row)
    {
        if (row.Kind == "track") Run(() => spotify.Play(row, selection, Life.Token, rows));
        else Go(new(row.Kind == "artist" ? Shelf.Artist : row.Kind == "album" ? Shelf.Album : Shelf.Playlist, row.Name, row.Id, Source: row));
    }

    async void Run(Func<Task> action)
    {
        try
        {
            Status.Text = "";
            await action();
            await Task.Delay(350, Life.Token);
            Refresh();
        }
        catch (Exception e) { if (!Life.IsCancellationRequested) Status.Text = SpotifySession.Explain(e); }
    }

    void Control(string command)
    {
        if (playing is { } song) Run(() => spotify.Control(command, song.State, slider.Value, Life.Token));
    }

    void Save()
    {
        if (playing is not { } song || heart.Content as string == "♥") return;
        Run(async () =>
        {
            await spotify.SaveTrack("spotify:track:" + song.Id, Life.Token);
            if (playing?.Id == song.Id) heart.Content = "♥";
            Host.Widget.Inspect();
        });
    }

    async void Refresh()
    {
        if (reading || !spotify.Connected || Life.IsCancellationRequested) return;
        reading = true;
        try
        {
            var next = await spotify.ReadPlayer(Life.Token);
            if (!spotify.Connected || Life.IsCancellationRequested) return;
            bool changed = next?.Id != playing?.Id;
            playing = next;
            player.IsVisible = next != null;
            if (next == null) return;
            var state = next.State;
            now.Text = next.Title;
            details.Text = next.Artist + "  ·  " + next.Device;
            toggle.Content = state.Playing ? "Ⅱ" : "▶";
            toggle.IsEnabled = state.Toggle;
            slider.IsEnabled = state.Seek;
            if (!dragging) slider.Value = state.Length > 0 ? state.Current / state.Length : 0;
            if (changed)
            {
                heart.Content = "♡";
                var (art, _) = await Covers.Load(next.Picture, Life.Token);
                if (!spotify.Connected || Life.IsCancellationRequested) { art?.Dispose(); return; }
                cover.Background = art == null ? Ink(Colors.Hover) : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
                playerImage?.Dispose();
                playerImage = art;
                if (await spotify.IsSaved("spotify:track:" + next.Id, Life.Token)) heart.Content = "♥";
            }
        }
        catch (Exception e) { if (!Life.IsCancellationRequested) Status.Text = SpotifySession.Explain(e); }
        finally { reading = false; }
    }
}
