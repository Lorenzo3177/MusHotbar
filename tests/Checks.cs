using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CheckBox = System.Windows.Controls.CheckBox;
using MusHotbar;

class Checks
{
    internal static void RenderFor(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static double SlidePosition(CheckBox box) =>
        ((TranslateTransform)box.Template.FindName("Slide", box)).X;

    static int checks;
    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        checks++;
    }

    static BitmapSource Art(string hi, string lo, string sun)
    {
        static Brush Paint(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.DrawRectangle(new LinearGradientBrush(((SolidColorBrush)Paint(hi)).Color,
                ((SolidColorBrush)Paint(lo)).Color, 90), null, new Rect(0, 0, 144, 144));
            d.DrawEllipse(Paint(sun), null, new Point(82, 64), 39, 39);
            d.DrawGeometry(Paint(lo), null, Geometry.Parse("M0,94 L27,72 58,94 88,78 110,83 144,68 144,144 0,144Z"));
            d.DrawGeometry(Paint(hi), null, Geometry.Parse("M0,80 L28,95 50,87 90,112 144,88 144,144 0,144Z"));
        }
        var result = new RenderTargetBitmap(144, 144, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    internal static void Save(BitmapSource source, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var output = File.Create(path);
        encoder.Save(output);
    }

    [STAThread]
    static void Main(string[] args)
    {
        var app = new Application();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (args.Contains("--icon"))
        {
            var visualIcon = new DrawingVisual();
            using (var d = visualIcon.RenderOpen())
            {
                var gradient = new LinearGradientBrush(Color.FromRgb(241, 246, 248), Color.FromRgb(148, 162, 174), 90);
                d.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(23, 31, 37)), null, new Rect(3, 3, 250, 250), 68, 68);
                int[] heights = { 54, 107, 164, 92, 42 };
                for (int i = 0; i < 5; i++)
                    d.DrawRoundedRectangle(gradient, null, new Rect(43 + 37 * i, 128 - heights[i] / 2, 23, heights[i]), 12, 12);
            }
            var targetIcon = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
            targetIcon.Render(visualIcon);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(targetIcon));
            using var png = new MemoryStream();
            encoder.Save(png);
            using var ico = new BinaryWriter(File.Create("MusHotbar.ico"));
            ico.Write(new byte[] { 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 1, 0, 32, 0 });
            ico.Write((int)png.Length);
            ico.Write(22);
            ico.Write(png.ToArray());
            return;
        }
        if (args.Contains("--session"))
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Startup += async (_, _) =>
            {
                try { await SessionCheck.Run(); }
                catch (Exception ex) { Console.WriteLine(ex); Environment.ExitCode = 1; }
                finally { app.Shutdown(); }
            };
            app.Run();
            return;
        }
        if (args.Contains("--dock"))
        {
            var slot = Dock.Locate(0, 8, Console.WriteLine);
            Console.WriteLine(slot);
            Console.WriteLine($"Fullscreen={Dock.Fullscreen(0, slot)}");
            return;
        }
        var samples = new[]{
            Art("#371612","#ec5326","#ffd172"),
            Art("#032f38","#16af93","#a2f1e4"),
            Art("#0f2040","#3261ed","#8fd0ff"),
            Art("#161616","#aaaaaa","#ffffff")
        };
        if (args.Contains("--spotify"))
        {
            Directory.CreateDirectory("dist");
            System.Threading.Tasks.Task.Run(SpotifyChecks.TestApi).GetAwaiter().GetResult();
            SpotifyChecks.Preview(samples);
            app.Shutdown();
            return;
        }
        var rng = new Random(13);
        var bytes = new byte[4];
        for (int i = 0; i < 1000; i++)
        {
            rng.NextBytes(bytes);
            if (i < 256) bytes[0] = bytes[1] = bytes[2] = (byte)i;
            bytes[3] = 255;
            var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, bytes, 4);
            var p = Palette.From(bitmap);
            double contrast(Color c) => (Palette.Light(c) + .05) / (.05 + Math.Max(Palette.Light(p.Left), Palette.Light(p.Right)));
            Check(contrast(p.Text) > 4.5 && contrast(p.Secondary) > 4.5, "contrast text");
            Check(contrast(p.Start) > 3 && contrast(p.End) > 3, "contrast wave");
            if (i < 256) Check(p.Start.R == p.Start.B && p.Text.R == p.Text.G && p.Right.G == p.Right.B, "grayscale");
        }
        var hot = Palette.From(samples[0]);
        var cold = Palette.From(samples[1]);
        Check(hot.Start.R > hot.Start.B && cold.Start.G > cold.Start.R, "hue");
        Check(hot.Left != cold.Left && hot.Text != cold.Text && hot.Rail != cold.Rail && hot.End != cold.End, "adaptive");
        Check(Widget.Time(95) == "1:35" && Widget.Time(3661) == "1:01:01", "time");
        var spectrum = new Spectrum();
        var bars = new float[Spectrum.Count];
        for (int i = 0; i < 2048; i++) spectrum.Push((float)Math.Sin(i * 2 * Math.PI * 440 / 48000), 48000);
        spectrum.Read(bars);
        Check(bars.Max() > .35 && Array.IndexOf(bars, bars.Max()) is 4 or 5, "440 Hz");
        for (int i = 0; i < 40; i++) spectrum.Read(bars);
        Check(bars.Max() < .01, "silence");

        var widget = new Widget(null, new SpotifySession(new SpotifyChecks()), new Preferences());
        int originalRadius = widget.Options.CornerRadius;
        foreach (var radius in new[] { 0, 12, 22, 32, -1 })
        {
            widget.Options.CornerRadius = radius;
            widget.UpdateCorners();
            Check(widget.Pill.CornerRadius.TopLeft == Math.Clamp(radius, 0, 22), "corner limit");
        }
        widget.Options.CornerRadius = originalRadius;
        var suspended = false;
        widget.SuspendRequested += () => suspended = true;
        widget.HandlePress(widget.OneLine, 1);
        Check(widget.Full.IsHitTestVisible && widget.Full.Visibility == Visibility.Visible, "first press is immediate");
        widget.HandlePress(widget.PlayIcon, 2);
        Check(suspended, "newly revealed button does not steal double-click");
        widget.Expand(false, false);
        Check(!widget.HandlePress(widget.Play, 1) && !widget.HandlePress(widget.Play, 2), "transport excluded");
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 27, 32)), null, new Rect(0, 0, 512, 486));
            for (int i = 0; i <= samples.Length; i++)
            {
                bool empty = i == samples.Length;
                var song = empty ? Track.Empty : new Track("Sunset Drive", "FM-84", samples[i], Palette.From(samples[i]));
                widget.ShowSong(song, false);
                var state = empty ? new Playback() : new Playback(false, true, true, true, true, 0, 268, 84);
                for (int j = 0; j < 2; j++)
                {
                    widget.Expand(j == 1, false);
                    widget.ShowPlayback(state);
                    if (!empty) for (int k = 0; k < 12; k++) widget.Meter.Bars[k] = (float)(.9 - .045 * k - .17 * Math.Sin(4 * k));
                    widget.Meter.InvalidateVisual();
                    var scene = widget.Scene;
                    scene.Measure(new Size(480, 48));
                    scene.Arrange(new Rect(0, 0, 480, 48));
                    scene.UpdateLayout();
                    var target = new RenderTargetBitmap(960, 96, 192, 192, PixelFormats.Pbgra32);
                    target.Render(scene);
                    dc.DrawImage(target, new Rect(16, 3 + i * 96 + j * 48, 480, 48));
                }
            }
        }
        var sheet = new RenderTargetBitmap(1024, 972, 192, 192, PixelFormats.Pbgra32);
        sheet.Render(visual);
        Directory.CreateDirectory("dist");
        Save(sheet, "dist/preview.png");
        widget.ShowSong(new Track("Sunset Drive", "FM-84", samples[1], Palette.From(samples[1])), false);
        var settings = new SettingsWindow(widget);
        var panel = settings.Panel;
        panel.Measure(new Size(388, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 388, panel.DesiredSize.Height));
        panel.UpdateLayout();
        RenderFor(350);
        foreach (var box in new[] { settings.Visualizer, settings.HideIdle, settings.Startup })
        {
            SettingsWindow.SetSwitch(box, false);
            Console.WriteLine($"Switch {box.Name}: {box.IsChecked}, X={SlidePosition(box)}");
            Check(SlidePosition(box) == (box.IsChecked == true ? 20 : 0), "initial state");
        }
        var preview = new RenderTargetBitmap(776, (int)Math.Ceiling(panel.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        preview.Render(panel);
        Save(preview, "dist/settings.png");
        // Change only the local visual state. No Click handler or settings writes.
        settings.ShowActivated = false;
        settings.ShowInTaskbar = false;
        settings.Opacity = 0;
        settings.Show();
        RenderFor(300);
        var toggle = settings.Visualizer;
        if (!SystemParameters.ClientAreaAnimation) Console.WriteLine("System animations disabled");
        foreach (var target in new[] { toggle.IsChecked != true, toggle.IsChecked == true })
        {
            toggle.IsChecked = target;
            RenderFor(75);
            Console.WriteLine($"Animated switch X={SlidePosition(toggle)}");
            if (SystemParameters.ClientAreaAnimation)
                Check(SlidePosition(toggle) is > 0 and < 20, "animated switch");
            RenderFor(250);
            Check(SlidePosition(toggle) == (target ? 20 : 0), "switch final state");
        }
        CapsuleChecks.Run(samples, Check);
        Console.WriteLine($"{checks} checks passed");
        app.Shutdown();
    }
}
