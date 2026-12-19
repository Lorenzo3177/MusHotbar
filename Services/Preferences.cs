using System.Text.Json;
using System.Diagnostics;

namespace MusHotbar;

internal sealed class Preferences
{
    static string Config => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string FileName => Path.Combine(Config, "mushotbar", "settings.json");
    static string Startup => Path.Combine(Config, "autostart", "mushotbar.desktop");
    public int Monitor { get; set; }
    public int Offset { get; set; } = 12;
    public int Radius { get; set; } = 20;
    public bool Visualizer { get; set; } = true;
    internal static bool Autostart
    {
        get => File.Exists(Startup);
        set
        {
            if (!value) { File.Delete(Startup); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(Startup)!);
            File.WriteAllText(Startup, "[Desktop Entry]\nType=Application\nName=MusHotbar\nExec=mushotbar --background\nIcon=mushotbar\nTerminal=false\n");
        }
    }

    public static Preferences Load()
    {
        try
        {
            var p = File.Exists(FileName) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new() : new Preferences();
            p.Offset = Math.Clamp(p.Offset, 0, 128);
            p.Radius = Math.Clamp(p.Radius, 0, 20);
            return p;
        }
        catch (Exception e) { Log.Error(e); return new(); }
    }

    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FileName + ".tmp", FileName, true);
    }
}

internal static class Log
{
    internal static void Error(Exception e) => Console.Error.WriteLine($"{e.GetType().Name} in {e.TargetSite?.Name}");
}

// secret-tool speaks to the user's Secret Service. Never put tokens in argv or settings.
internal static class Keyring
{
    static readonly SemaphoreSlim gate = new(1, 1);
    static async Task<string?> Run(string verb, string? input = null)
    {
        await gate.WaitAsync();
        try
        {
            var info = new ProcessStartInfo("/usr/bin/secret-tool", verb + " application mushotbar service spotify")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            };
            using var tool = Process.Start(info)!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                if (input != null) await tool.StandardInput.WriteAsync(input);
                tool.StandardInput.Close();
                var result = await tool.StandardOutput.ReadToEndAsync(limit.Token);
                await tool.WaitForExitAsync(limit.Token);
                return tool.ExitCode == 0 ? result : null;
            }
            finally { if (!tool.HasExited) tool.Kill(); }
        }
        catch (Exception e) { Log.Error(e); return null; }
        finally { gate.Release(); }
    }

    internal static async Task<string[]?> Load()
    {
        try { return JsonSerializer.Deserialize<string[]>(await Run("lookup") ?? "null"); }
        catch (JsonException) { return null; }
    }
    internal static async Task<bool> Save(string id, string token) =>
        await Run("store --label=MusHotbar", JsonSerializer.Serialize(new[] { id, token })) != null;
    internal static Task Clear() => Run("clear");
}
