using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;
using System.IO.Pipes;
using System.Reflection;

namespace MusHotbar;

internal static class Program
{
    internal static readonly string Name = "MusHotbar-" + Environment.UserName;
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--version")) { Console.WriteLine("MusHotbar 1.2.1-linux.1"); return 0; }
        using var instance = new Mutex(true, Name, out bool owner);
        if (!owner)
        {
            if (args.Contains("--background")) return 0;
            using var client = new NamedPipeClientStream(".", Name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            try
            {
                client.Connect(2500);
                client.WriteByte((byte)(args.Contains("--spotify") ? 1 : 0));
                return 0;
            }
            catch (Exception e) { Log.Error(e); return 1; }
        }
        return AppBuilder.Configure<App>().UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}

internal sealed class App : Application
{
    internal readonly Preferences Options = Preferences.Load();
    internal readonly SpotifySession Spotify = new();
    internal readonly Media Media = new();
    internal readonly Desktop Desktop = new();
    internal Capsule Widget = null!;
    internal WindowIcon Icon = null!;
    readonly CancellationTokenSource life = new();
    readonly DispatcherTimer display = new() { Interval = TimeSpan.FromMilliseconds(850) };
    TrayIcon? tray;
    Settings? settings;
    Mini? mini;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            using var image = Assembly.GetExecutingAssembly().GetManifestResourceStream("MusHotbar.MusHotbar.png")!;
            Icon = new WindowIcon(image);
            Widget = new Capsule(this);
            var menu = new NativeMenu();
            void Item(string title, Action click)
            {
                var item = new NativeMenuItem(title);
                item.Click += (_, _) => click();
                menu.Items.Add(item);
            }
            Item("Настройки", OpenSettings);
            Item("Вернуть капсулу", () => { if (Widget.State.Suspended) Suspend(false); Widget.Restore(); });
            Item("Мини-плеер Spotify", OpenSpotify);
            Item("Выйти", Quit);
            tray = new TrayIcon { Icon = Icon, ToolTipText = "MusHotbar", Menu = menu, IsVisible = true };
            tray.Clicked += (_, _) => OpenSettings();
            TrayIcon.SetIcons(this, new TrayIcons { tray });
            desktop.Exit += (_, _) =>
            {
                life.Cancel();
                display.Stop();
                Widget.Stop();
                Media.Dispose();
                Spotify.Dispose();
                Desktop.Dispose();
                tray.Dispose();
            };
            Desktop.Shortcut += Shortcut;
            display.Tick += (_, _) => { if (!Widget.State.Suspended) Widget.PositionOnScreen(); };
            Dispatcher.UIThread.Post(() =>
            {
                _ = Listen(life.Token);
                Desktop.Start();
                display.Start();
                Widget.PositionOnScreen();
                _ = Media.Watch();
                _ = Spotify.Restore();
                if (desktop.Args?.Contains("--spotify") == true) OpenSpotify();
                else if (desktop.Args?.Contains("--background") != true) OpenSettings();
            });
        }
        base.OnFrameworkInitializationCompleted();
    }

    async Task Listen(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                using var server = new NamedPipeServerStream(Program.Name, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token);
                var command = new byte[1];
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(2000);
                try
                {
                    if (await server.ReadAsync(command, timeout.Token) == 1)
                    {
                        if (command[0] == 1) Shortcut();
                        else OpenSettings();
                    }
                }
                catch (Exception e) when (e is IOException or OperationCanceledException) { }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error(e); }
    }

    internal void Suspend(bool value)
    {
        if (value) { mini?.Close(); settings?.Close(); }
        Widget.Suspend(value);
        if (tray != null) tray.ToolTipText = value ? "MusHotbar · Остановлен" : "MusHotbar";
    }

    void Shortcut()
    {
        if (Widget.State.Suspended || Widget.Restore()) return;
        if (mini?.IsActive == true) mini.Close();
        else OpenSpotify();
    }

    internal void OpenSettings()
    {
        if (Widget.State.Suspended) { Suspend(false); return; }
        if (settings == null)
        {
            settings = new Settings(this);
            settings.Closed += (_, _) => settings = null;
        }
        settings.Show();
        settings.Activate();
    }

    internal void OpenSpotify()
    {
        if (Widget.State.Suspended) Suspend(false);
        if (mini == null)
        {
            mini = new Mini(this);
            mini.Closed += (_, _) => mini = null;
        }
        mini.Show();
        mini.Activate();
    }
    internal void Quit() => ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown();
}
