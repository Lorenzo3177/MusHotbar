using Forms = System.Windows.Forms;

namespace MusHotbar;

// Lifetime of the notification icon is independent of every WPF window.
internal sealed class TrayHost : IDisposable
{
    readonly Forms.NotifyIcon icon;
    readonly System.Drawing.Icon? image;
    readonly Func<Widget> create;
    readonly Action quit;
    bool disposed;
    internal Widget? Current { get; private set; }
    internal SettingsWindow? Settings { get; private set; }

    internal TrayHost(Func<Widget> create, Action quit)
    {
        this.create = create;
        this.quit = quit;
        image = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        icon = new Forms.NotifyIcon { Icon = image, Visible = true };
        // A native double-click also produces a single click. Only handle the former.
        icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ActivateTray();
        };
    }

    internal void ActivateTray()
    {
        if (disposed) return;
        if (Current == null) Resume();
        else ShowSettings();
    }

    internal void Resume()
    {
        if (disposed || Current != null) return;
        var widget = Current = create();
        Application.Current.MainWindow = widget;
        widget.SuspendRequested += Suspend;
        widget.SettingsRequested += ShowSettings;
        widget.Closed += WidgetClosed;
        icon.Text = "MusHotbar · Двойной щелчок — настройки";
        widget.Show();
    }

    void WidgetClosed(object? sender, EventArgs args)
    {
        if (sender != Current) return;
        Current = null;
        quit();
    }

    internal void Suspend()
    {
        if (Current is not { } widget) return;
        Current = null;
        Settings?.Close();
        widget.Closed -= WidgetClosed;
        widget.SuspendRequested -= Suspend;
        widget.SettingsRequested -= ShowSettings;
        widget.Close();
        icon.Text = "MusHotbar остановлен · Двойной щелчок — включить";
    }

    void ShowSettings()
    {
        if (Current == null || disposed) return;
        if (Settings == null)
        {
            var window = Settings = new SettingsWindow(Current);
            window.SuspendRequested += Suspend;
            window.ExitRequested += quit;
            window.Closed += (_, _) => Settings = null;
            window.Show();
        }
        if (Settings.WindowState == WindowState.Minimized) Settings.WindowState = WindowState.Normal;
        Settings.Activate();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Suspend();
        icon.Visible = false;
        icon.Dispose();
        image?.Dispose();
    }
}
