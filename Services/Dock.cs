using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Forms;

namespace MusHotbar;

internal readonly record struct Slot(int X, int Y, int Width, int Height, double Scale, bool Floating, bool Capsule = false, int TopInset = 0)
{
    public double Room => Math.Floor(Width / Scale);
    public double Thickness => Math.Min(44, Math.Floor(Height / Scale) - 4);
}

internal static class Dock
{
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Bounds rect);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern int GetClassNameW(IntPtr hwnd, System.Text.StringBuilder buffer, int length);

    public static bool Fullscreen(IntPtr widget, Slot slot)
    {
        var handle = GetForegroundWindow();
        if (handle == 0 || handle == widget || handle == GetShellWindow() || !GetWindowRect(handle, out var r)) return false;
        var monitor = Screen.FromPoint(new System.Drawing.Point(slot.X, slot.Y)).Bounds;
        if (r.Left > monitor.Left || r.Top > monitor.Top || r.Right < monitor.Right || r.Bottom < monitor.Bottom) return false;
        var name = new System.Text.StringBuilder(128);
        GetClassNameW(handle, name, 128);
        return name.ToString() is not ("WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    static IEnumerable<IntPtr> Taskbars()
    {
        foreach (var name in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
        {
            IntPtr last = 0;
            while ((last = FindWindowEx(0, last, name, null)) != 0) yield return last;
        }
    }

    static Screen Display(int index)
    {
        var screens = Screen.AllScreens.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X).ToArray();
        return screens.ElementAtOrDefault(index) ?? screens[0];
    }

    public static Slot LocateCapsule(int monitor, int offset)
    {
        var screen = Display(monitor);
        var handle = MonitorFromPoint(screen.Bounds.Location, 2);
        double scale = GetDpiForMonitor(handle, 0, out var dpi, out _) == 0 ? Math.Max(1, dpi / 96d) : 1;
        return CapsuleSlot(screen.WorkingArea, scale, offset);
    }

    internal static Slot CapsuleSlot(System.Drawing.Rectangle area, double scale, int offset)
    {
        int width = Math.Min(area.Width, (int)Math.Round(360 * scale));
        int height = (int)Math.Round(166 * scale);
        int top = Math.Clamp((int)Math.Round(offset * scale), 0, Math.Max(0, area.Height - height));
        return new(area.Left + (area.Width - width) / 2, area.Top + top, width, height, scale, true, true, top);
    }

    public static Slot Locate(int monitor, int offset, Action<string>? trace = null)
    {
        var screen = Display(monitor);
        var area = screen.WorkingArea;
        double scale = 1;
        int pad = offset;
        foreach (var bar in Taskbars())
        {
            if (!GetWindowRect(bar, out var r) || !screen.Bounds.Contains((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2)) continue;
            scale = Math.Max(1, GetDpiForWindow(bar) / 96.0);
            pad = (int)(offset * scale);
            int height = r.Bottom - r.Top;
            if (height < 36 * scale || height > 90 * scale || r.Top < screen.Bounds.Top || r.Bottom > screen.Bounds.Bottom) break;
            var occupied = new List<(int left, int right)>();
            try
            {
                var root = AutomationElement.FromHandle(bar);
                var cache = new CacheRequest();
                cache.Add(AutomationElement.BoundingRectangleProperty);
                using var scope = cache.Activate();
                var targets = root.FindAll(TreeScope.Descendants, new System.Windows.Automation.OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.SplitButton),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem)));
                foreach (AutomationElement child in targets)
                {
                    Rect box = child.Cached.BoundingRectangle;
                    if (box.IsEmpty || box.Width < 1 || box.Bottom <= r.Top || box.Top >= r.Bottom) continue;
                    trace?.Invoke($"{child.Current.ClassName} {box}");
                    occupied.Add(((int)box.Left - 4, (int)box.Right + 4));
                }
            }
            catch (Exception e) { Log.Error(e); break; }
            if (occupied.Count == 0) break;
            int left = r.Left + pad;
            // Accept the space before Start or the first left-side block of pinned apps.
            foreach (var item in occupied.OrderBy(o => o.left))
            {
                if (item.right <= left) continue;
                if (item.left - left >= 190 * scale)
                    return new(left, r.Top, item.left - left, height, scale, false);
                left = Math.Max(left, item.right + pad);
                if (left > r.Left + (r.Right - r.Left) * .27) break;
            }
        }
        // On a crowded or inaccessible taskbar, keep every shell control reachable.
        return new(area.Left + pad, area.Bottom - (int)(52 * scale), area.Width - pad * 2, (int)(48 * scale), scale, true);
    }
}
