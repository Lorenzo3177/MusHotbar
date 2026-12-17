using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Animation;
using CheckBox = System.Windows.Controls.CheckBox;
using Forms = System.Windows.Forms;

namespace MusHotbar;

internal partial class SettingsWindow : Window
{
    readonly Widget widget;
    readonly Preferences prefs;
    internal event Action? SuspendRequested;
    internal event Action? ExitRequested;

    void InitializeSwitch(object sender, RoutedEventArgs e) => SetSwitch((CheckBox)sender, false);
    void AnimateSwitch(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (box.IsLoaded) SetSwitch(box, SystemParameters.ClientAreaAnimation);
    }

    internal static void SetSwitch(CheckBox box, bool animate)
    {
        bool on = box.IsChecked == true;
        var slide = (TranslateTransform)box.Template.FindName("Slide", box);
        var stretch = (ScaleTransform)box.Template.FindName("StretchKnob", box);
        var tint = (UIElement)box.Template.FindName("Tint", box);
        var knob = (UIElement)box.Template.FindName("DarkKnob", box);
        DoubleAnimation Glide(double from, double to) => new(from, to, TimeSpan.FromMilliseconds(225))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        double start = slide.X;
        double destination = on ? 20 : 0;
        slide.X = destination;
        slide.BeginAnimation(TranslateTransform.XProperty, animate ? Glide(start, destination) : null);
        foreach (var layer in new[] { tint, knob })
        {
            double opacity = layer.Opacity;
            layer.Opacity = on ? 1 : 0;
            layer.BeginAnimation(OpacityProperty, animate ? Glide(opacity, on ? 1 : 0) : null);
        }
        if (!animate) return;
        // Stretch briefly while moving, then gently settle back to a circle.
        static DoubleAnimationUsingKeyFrames Bounce(double peak, double rebound)
        {
            var motion = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            foreach (var (value, ms) in new[] { (peak, 65), (rebound, 165), (1d, 280) })
                motion.KeyFrames.Add(new EasingDoubleKeyFrame(value, TimeSpan.FromMilliseconds(ms),
                    new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            return motion;
        }
        stretch.BeginAnimation(ScaleTransform.ScaleXProperty, Bounce(1.25, .94));
        stretch.BeginAnimation(ScaleTransform.ScaleYProperty, Bounce(.90, 1.06));
    }

    internal SettingsWindow(Widget widget)
    {
        this.widget = widget;
        prefs = widget.Options;
        InitializeComponent();
        Resources.MergedDictionaries.Add(widget.Resources);
        if (widget.IsLoaded && !widget.ShortcutBound) Shortcut.Text = "Сочетание занято";
        Art.SetBinding(System.Windows.Controls.Border.BackgroundProperty, new Binding("Background") { Source = widget.Cover });
        MusicNote.SetBinding(VisibilityProperty, new Binding("Visibility") { Source = widget.Note });
        Song.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding("Text") { Source = widget.TitleText });
        Artist.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding("Text") { Source = widget.ArtistText });
        Artist.SetBinding(VisibilityProperty, new Binding("Visibility") { Source = widget.ArtistText });
        Visualizer.IsChecked = prefs.Visualizer;
        HideIdle.IsChecked = prefs.HideIdle;
        Radius.Value = prefs.CornerRadius;
        UpdateRadius();
        Radius.ValueChanged += (_, _) =>
        {
            UpdateRadius();
            if (!Radius.IsMouseCaptureWithin) prefs.Save();
        };
        Radius.LostMouseCapture += (_, _) => prefs.Save();
        try { Startup.IsChecked = Preferences.AutoStart; }
        catch (Exception ex) { Log.Error(ex); Startup.IsEnabled = false; }
        UpdateLabels();
        Activated += (_, _) => UpdateLabels();
    }

    void UpdateRadius()
    {
        prefs.CornerRadius = (int)Math.Round(Radius.Value);
        RadiusValue.Text = $"{prefs.CornerRadius} px";
        PreviewCard.CornerRadius = new CornerRadius(prefs.CornerRadius * 62.0 / 44);
        widget.UpdateCorners();
    }

    void UpdateLabels()
    {
        int count = Forms.Screen.AllScreens.Length;
        int index = prefs.Monitor < count ? prefs.Monitor : 0;
        ScreenName.Text = index == 0 ? "Основной" : $"Экран {index + 1}";
        ScreenPrev.IsEnabled = ScreenNext.IsEnabled = count > 1;
        Offset.Text = $"{prefs.Offset} px";
        Less.IsEnabled = prefs.Offset > 4;
        More.IsEnabled = prefs.Offset < 128;
    }

    void ChangeScreen(object sender, RoutedEventArgs e)
    {
        int count = Forms.Screen.AllScreens.Length;
        var index = prefs.Monitor < count ? prefs.Monitor : 0;
        prefs.Monitor = (index + (sender == ScreenNext ? 1 : -1) + count) % count;
        UpdateOptions(sender, e);
    }
    void ChangeOffset(object sender, RoutedEventArgs e)
    {
        prefs.Offset = Math.Clamp(prefs.Offset + (sender == More ? 4 : -4), 4, 128);
        UpdateOptions(sender, e);
    }
    void UpdateOptions(object sender, RoutedEventArgs e)
    {
        prefs.Visualizer = Visualizer.IsChecked == true;
        prefs.HideIdle = HideIdle.IsChecked == true;
        UpdateLabels();
        widget.ApplyOptions();
    }
    void UpdateStartup(object sender, RoutedEventArgs e)
    {
        try { Preferences.AutoStart = Startup.IsChecked == true; }
        catch (Exception ex)
        {
            Startup.IsChecked = Startup.IsChecked != true;
            Log.Error(ex);
            MessageBox.Show(this, "Не удалось изменить автозапуск.", "MusHotbar");
        }
    }
    void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }
    void KeyPressed(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
    void Dismiss(object sender, RoutedEventArgs e) => Close();
    void OpenLibrary(object sender, RoutedEventArgs e) => widget.ShowSpotify();
    void Pause(object sender, RoutedEventArgs e) => SuspendRequested?.Invoke();
    void ExitApp(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
