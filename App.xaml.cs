using System.Threading;
namespace MusHotbar;

public partial class App : Application
{
    Mutex? singleton;
    TrayHost? tray;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        singleton = new Mutex(true, @"Local\MusHotbar.Widget", out bool owner);
        if (!owner) { Shutdown(); return; }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        tray = new TrayHost(() => new Widget(), () => Shutdown());
        tray.Resume();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        singleton?.Dispose();
        base.OnExit(e);
    }
}
