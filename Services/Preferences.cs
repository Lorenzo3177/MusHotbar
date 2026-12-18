using System.Text.Json;
using Microsoft.Win32;

namespace MusHotbar;

internal class Preferences
{
    public bool Visualizer { get; set; } = true;
    public bool HideIdle { get; set; }
    public bool Capsule { get; set; }
    public int CapsuleOffset { get; set; } = 12;
    public int CapsuleRadius { get; set; } = 20;
    public int Offset { get; set; } = 8;
    public int CornerRadius { get; set; } = 12;
    public int Monitor { get; set; }
    string fileName = Path.Combine(Log.Home, "settings.json");
    public static Preferences Load(string? path = null)
    {
        var preferences = new Preferences();
        path ??= preferences.fileName;
        try
        {
            if (File.Exists(path))
                preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? preferences;
        }
        catch (Exception e) { Log.Error(e); }
        preferences.fileName = path;
        return preferences;
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(fileName))!);
            File.WriteAllText(fileName, JsonSerializer.Serialize(this));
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
