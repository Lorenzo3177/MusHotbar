using System.Text.Json;
using Microsoft.Win32;

namespace MusHotbar;

internal class Preferences
{
    public bool Visualizer { get; set; } = true;
    public bool HideIdle { get; set; }
    public int Offset { get; set; } = 8;
    public int CornerRadius { get; set; } = 12;
    public int Monitor { get; set; }
    static string FileName => Path.Combine(Log.Home, "settings.json");
    public static Preferences Load()
    {
        try { if (File.Exists(FileName)) return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new(); }
        catch (Exception e) { Log.Error(e); }
        return new();
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Home);
            File.WriteAllText(FileName, JsonSerializer.Serialize(this));
        }
        catch (Exception e) { Log.Error(e); }
    }
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool AutoStart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue("MusHotbar") is string;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue("MusHotbar", "\"" + Environment.ProcessPath + "\"");
            else k.DeleteValue("MusHotbar", false);
        }
    }
}

internal static class Log
{
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusHotbar");
    public static void Error(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Home);
            string file = Path.Combine(Home, "errors.log");
            using var writer = new StreamWriter(file, File.Exists(file) && new FileInfo(file).Length < 262144);
            writer.WriteLine($"{DateTime.Now:s} {e.GetType().Name} {e.HResult:X} {e.TargetSite?.Name}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
