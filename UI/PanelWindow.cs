using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using static MusHotbar.Paint;

namespace MusHotbar;

internal class PanelWindow : Window
{
    protected readonly App Host;
    protected readonly DockPanel Body = new() { LastChildFill = true };
    protected readonly StackPanel Head = new() { Spacing = 10, Margin = new(0, 0, 0, 10) };
    protected readonly TextBlock Status = Label("", 12);
    protected readonly CancellationTokenSource Life = new();
    readonly Border panel;
    protected Palette Colors => Host.Widget.Song.Theme;
    protected static TextBlock Label(string text, double size = 14, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    protected static Button ButtonFor(string title, Action click)
    {
        var b = new Button
        {
            Content = title,
            CornerRadius = new(12),
            Padding = new(12, 8),
            Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        b.Click += (_, _) => click();
        return b;
    }
    protected static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in controls) row.Children.Add(c);
        return row;
    }
    protected static DockPanel End(Control fill, Control end)
    {
        var row = new DockPanel();
        DockPanel.SetDock(end, Dock.Right);
        row.Children.Add(end);
        row.Children.Add(fill);
        return row;
    }

    protected PanelWindow(App host, string title, double width, double height)
    {
        Host = host;
        Title = title;
        Icon = host.Icon;
        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        CanResize = false;
        host.Desktop.Configure(this, capsule: false);
        void ClipPanel() => host.Desktop.Shape(this, new Rect(ClientSize), 24);
        Opened += (_, _) => ClipPanel();
        SizeChanged += (_, _) => ClipPanel();
        ScalingChanged += (_, _) => ClipPanel();
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Width = width;
        Height = height;
        if (Screens.Primary is { } display) MaxHeight = display.WorkingArea.Height / display.Scaling - 16;
        var header = End(Label(title, 19, true), ButtonFor("✕", Close));
        header.Background = Brushes.Transparent;
        header.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        Head.Children.Add(header);
        DockPanel.SetDock(Head, Dock.Top);
        Body.Children.Add(Head);
        Status.TextWrapping = TextWrapping.Wrap;
        Status.Margin = new(0, 5);
        DockPanel.SetDock(Status, Dock.Bottom);
        Body.Children.Add(Status);
        Content = panel = new Border { Child = Body, CornerRadius = new(24), BorderThickness = new(1), Padding = new(21, 15, 21, 18) };
        ApplyColors();
        Host.Widget.Changed += ApplyColors;
        Closed += (_, _) => { Host.Widget.Changed -= ApplyColors; Life.Cancel(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    void ApplyColors()
    {
        foreach (var key in new[] { "SliderThumbBackground", "SliderTrackValueFill", "ToggleSwitchFillOn", "ToggleSwitchStrokeOn" })
        {
            Resources[key] = Ink(Colors.Start);
            Resources[key + "PointerOver"] = Ink(Colors.End);
            Resources[key + "Pressed"] = Ink(Colors.Secondary);
        }
        foreach (var suffix in new[] { "", "PointerOver", "Pressed" })
            Resources["ToggleSwitchKnobFillOn" + suffix] = Ink(Colors.CapsuleLeft);
        panel.Background = Gradient(Colors.Left, Colors.Right);
        panel.BorderBrush = Ink(Colors.Edge);
        Foreground = Ink(Colors.Text);
        Status.Foreground = Ink(Colors.Secondary);
    }
}

internal sealed class Settings : PanelWindow
{
    readonly TextBlock name = Label("", 15, true), artist = Label("", 12);
    readonly Border art = new() { Width = 46, Height = 46, CornerRadius = new(11), ClipToBounds = true, Margin = new(0, 0, 12, 0) };
    readonly Button restore;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public Settings(App host) : base(host, "MusHotbar", 406, 602)
    {
        Title = "MusHotbar · Настройки";
        var prefs = host.Options;
        var widget = host.Widget;
        var card = new DockPanel();
        card.Children.Add(art);
        card.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3, Children = { name, artist } });
        Head.Children.Add(new Border { Background = Ink(Colors.Hover), CornerRadius = new(16), Padding = new(12), Child = card });
        var main = new StackPanel { Spacing = 10 };
        Body.Children.Add(new ScrollViewer { Content = main, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        void Save()
        {
            try { prefs.Save(); widget.PositionOnScreen(); widget.Wake(); }
            catch (Exception e) { Log.Error(e); Status.Text = "Не удалось сохранить настройки."; }
        }
        void Toggle(string text, bool value, Action<bool> apply)
        {
            var control = new ToggleSwitch { IsChecked = value, OnContent = "", OffContent = "", MinWidth = 0, Width = 52 };
            control.IsCheckedChanged += (_, _) =>
            {
                try { apply(control.IsChecked == true); }
                catch (Exception e) { Log.Error(e); Status.Text = "Не удалось изменить настройку."; }
            };
            main.Children.Add(End(Label(text), control));
        }
        void SliderRow(string text, int value, int max, Action<int> change)
        {
            var label = Label($"{value} px", 13);
            label.Width = 54;
            label.TextAlignment = TextAlignment.Right;
            var slider = new Slider { Minimum = 0, Maximum = max, Value = value, Width = 135, TickFrequency = 1, IsSnapToTickEnabled = true };
            slider.ValueChanged += (_, _) => { int v = (int)slider.Value; label.Text = $"{v} px"; change(v); Save(); };
            main.Children.Add(End(Label(text), Row(slider, label)));
        }
        Toggle("Аудиовизуализатор", prefs.Visualizer, v => { prefs.Visualizer = v; Save(); });
        Toggle("Запускать при входе", Preferences.Autostart, v => Preferences.Autostart = v);
        var screens = Screens.All;
        var monitor = new ComboBox
        {
            ItemsSource = screens.Select((s, i) => $"{i + 1}  ·  {s.Bounds.Width} × {s.Bounds.Height}").ToArray(),
            SelectedIndex = Math.Clamp(prefs.Monitor, 0, Math.Max(0, screens.Count - 1)),
            MinWidth = 173
        };
        monitor.SelectionChanged += (_, _) => { prefs.Monitor = monitor.SelectedIndex; Save(); };
        main.Children.Add(End(Label("Монитор"), monitor));
        SliderRow("Отступ сверху", prefs.Offset, 128, v => prefs.Offset = v);
        SliderRow("Скругление", prefs.Radius, 20, v => prefs.Radius = v);
        var spotify = ButtonFor("Spotify   ·   Мини-плеер                       Ctrl + \\", host.OpenSpotify);
        spotify.HorizontalAlignment = HorizontalAlignment.Stretch;
        main.Children.Add(spotify);
        var hint = Label("Смахните капсулу влево или вправо с зажатой ЛКМ. Нажмите Ctrl + \\ для возврата. На паузе капсула скроется через 5 секунд после сворачивания.", 13);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Opacity = .8;
        main.Children.Add(hint);
        restore = ButtonFor("Вернуть капсулу", () => widget.Restore());
        main.Children.Add(restore);
        main.Children.Add(End(ButtonFor("Остановить виджет", () => host.Suspend(true)), ButtonFor("Выйти", host.Quit)));
        widget.Changed += Update;
        Update();
        timer.Tick += (_, _) => Status.Text = Host.Desktop.Bound ? "" : "Ctrl + \\ недоступно. Назначьте в Xfce команду mushotbar --spotify.";
        timer.Start();
        Closed += (_, _) => { widget.Changed -= Update; timer.Stop(); };
    }

    void Update()
    {
        var song = Host.Widget.Song;
        name.Text = song.Title;
        artist.Text = string.IsNullOrEmpty(song.Artist) ? "Капсула  ·  Xfce" : song.Artist;
        art.Background = song.Art == null ? Gradient(Colors.Start, Colors.End) : new ImageBrush(song.Art) { Stretch = Stretch.UniformToFill };
        restore.IsVisible = Host.Widget.State.Manual;
    }
}
