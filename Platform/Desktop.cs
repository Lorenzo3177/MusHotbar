using System.Diagnostics;

namespace MusHotbar;

internal sealed class Desktop : IDisposable
{
    Process? helper;
    public event Action? Shortcut;
    public event Action<bool>? Fullscreen;
    internal bool Bound { get; private set; }

    internal void Start()
    {
        if (!OperatingSystem.IsLinux()) return;
        try
        {
            helper = new Process
            {
                StartInfo = new(Path.Combine(AppContext.BaseDirectory, "mushotbar-x11"))
                { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true }
            };
            helper.OutputDataReceived += (_, e) => Dispatcher.UIThread.Post(() =>
            {
                switch (e.Data)
                {
                    case "bound": Bound = true; break;
                    case "busy": Bound = false; break;
                    case "shortcut": Shortcut?.Invoke(); break;
                    case "fullscreen": Fullscreen?.Invoke(true); break;
                    case "desktop": Fullscreen?.Invoke(false); break;
                }
            });
            helper.Start();
            helper.BeginOutputReadLine();
        }
        catch (Exception e) { Log.Error(e); helper?.Dispose(); helper = null; }
    }

    internal void Configure(Window window, bool capsule)
    {
        window.ShowInTaskbar = false;
        X11Properties.SetNetWmWindowType(window, capsule
            ? Avalonia.Controls.Platform.X11NetWmWindowType.Dock
            : Avalonia.Controls.Platform.X11NetWmWindowType.Utility);
        window.Opened += (_, _) =>
        {
            if (window.TryGetPlatformHandle()?.Handle is { } id) Send($"skip {id}");
        };
    }

    string? shape;
    internal void Drop(Window window, IEnumerable<Point> outline)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } id) return;
        var cmd = new System.Text.StringBuilder($"drop {id}");
        foreach (var point in outline)
        {
            cmd.Append(' ').Append((int)Math.Round(point.X * window.RenderScaling));
            cmd.Append(' ').Append((int)Math.Round(point.Y * window.RenderScaling));
        }
        shape = null;
        Send(cmd.ToString());
    }

    internal void Shape(Window window, Rect bounds, double radius)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } id) return;
        int Px(double n) => (int)Math.Round(n * window.RenderScaling);
        string command = $"shape {id} {Px(bounds.X)} {Px(bounds.Y)} {Px(bounds.Width)} {Px(bounds.Height)} {Px(radius)}";
        if (window is not Capsule) Send(command);
        else if (command != shape) Send(shape = command);
    }

    internal void Send(string command)
    {
        try { if (helper is { HasExited: false }) helper.StandardInput.WriteLine(command); }
        catch (IOException e) { Log.Error(e); }
    }

    public void Dispose()
    {
        if (helper is not null)
        {
            helper.StandardInput.Close();
            helper.Dispose();
            helper = null;
        }
    }
}
