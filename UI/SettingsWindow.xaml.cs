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
    bool settingMode;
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
        MaxHeight = SystemParameters.WorkArea.Height - 16;
        if (widget.IsLoaded && !widget.ShortcutBound)
        {
            Shortcut.Text = "Сочетание занято";
            CapsuleHint.Text = "Смахните капсулу влево или вправо с зажатой ЛКМ. Вернуть её можно в настройках.";
        }
        Art.SetBinding(System.Windows.Controls.Border.BackgroundProperty, new Binding("Background") { Source = widget.Cover });
        MusicNote.SetBinding(VisibilityProperty, new Binding("Visibility") { Source = widget.Note });
        Song.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding("Text") { Source = widget.TitleText });
        Artist.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new Binding("Text") { Source = widget.ArtistText });
        Artist.SetBinding(VisibilityProperty, new Binding("Visibility") { Source = widget.ArtistText });
        Visualizer.IsChecked = prefs.Visualizer;
        HideIdle.IsChecked = prefs.HideIdle;
        ShowMode(false);
        Radius.ValueChanged += (_, _) =>
        {
            if (settingMode) return;
            UpdateRadius();
            if (!Radius.IsMouseCaptureWithin) prefs.Save();
        };
        Radius.LostMouseCapture += (_, _) => prefs.Save();
        try { Startup.IsChecked = Preferences.AutoStart; }
        catch (Exception ex) { Log.Error(ex); Startup.IsEnabled = false; }
        UpdateLabels();
        UpdateRestoreButton();
        widget.ManualVisibilityChanged += UpdateRestoreButton;
        Closed += (_, _) => widget.ManualVisibilityChanged -= UpdateRestoreButton;
        Activated += (_, _) => UpdateLabels();
    }

    void ChangeMode(object sender, RoutedEventArgs e)
    {
        bool capsule = sender == CapsuleMode;
        if (prefs.Capsule == capsule) return;
        prefs.Capsule = capsule;
        widget.ApplyOptions();
        ShowMode(SystemParameters.ClientAreaAnimation);
        UpdateLabels();
    }

    void ShowMode(bool animate)
    {
        bool capsule = prefs.Capsule;
        double start = ModeSlide.X + (System.Windows.Controls.Grid.GetColumn(Choice) - (capsule ? 1 : 0)) * Choice.ActualWidth;
        System.Windows.Controls.Grid.SetColumn(Choice, capsule ? 1 : 0);
        ModeSlide.BeginAnimation(TranslateTransform.XProperty, animate ?
            new DoubleAnimation(start, 0, TimeSpan.FromMilliseconds(225))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            } : null);
        HotbarMode.FontWeight = capsule ? FontWeights.Normal : FontWeights.SemiBold;
        CapsuleMode.FontWeight = capsule ? FontWeights.SemiBold : FontWeights.Normal;
        HotbarMode.Opacity = capsule ? .7 : 1;
        CapsuleMode.Opacity = capsule ? 1 : .7;
        OffsetLabel.Text = capsule ? "Отступ сверху" : "Отступ слева";
        HotbarHint.Visibility = capsule ? Visibility.Collapsed : Visibility.Visible;
        CapsuleHint.Visibility = capsule ? Visibility.Visible : Visibility.Collapsed;
        HideIdle.Content = capsule ? "Скрывать на паузе" : "Скрывать без музыки";
        HideIdle.IsEnabled = !capsule;
        HideIdle.IsChecked = capsule || prefs.HideIdle;
        HideIdle.Opacity = capsule ? .65 : 1;
        settingMode = true;
        Radius.Maximum = capsule ? 20 : 22;
        Radius.Value = capsule ? prefs.CapsuleRadius : prefs.CornerRadius;
        settingMode = false;
        UpdateRadius();
    }

    void UpdateRadius()
    {
        int value = (int)Math.Round(Radius.Value);
        if (prefs.Capsule) prefs.CapsuleRadius = value;
        else prefs.CornerRadius = value;
        RadiusValue.Text = $"{value} px";
        PreviewCard.CornerRadius = new CornerRadius(value * 31.0 / Radius.Maximum);
        widget.UpdateCorners();
    }

    int CurrentOffset => prefs.Capsule ? prefs.CapsuleOffset : prefs.Offset;
    int MinimumOffset => prefs.Capsule ? 0 : 4;

    void UpdateLabels()
    {
        int count = Forms.Screen.AllScreens.Length;
        int index = prefs.Monitor < count ? prefs.Monitor : 0;
        ScreenName.Text = index == 0 ? "Основной" : $"Экран {index + 1}";
        ScreenPrev.IsEnabled = ScreenNext.IsEnabled = count > 1;
        Offset.Text = $"{CurrentOffset} px";
        Less.IsEnabled = CurrentOffset > MinimumOffset;
        More.IsEnabled = CurrentOffset < 128;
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
        int value = Math.Clamp(CurrentOffset + (sender == More ? 4 : -4), MinimumOffset, 128);
        if (prefs.Capsule) prefs.CapsuleOffset = value;
        else prefs.Offset = value;
        UpdateOptions(sender, e);
    }
    void UpdateOptions(object sender, RoutedEventArgs e)
    {
        prefs.Visualizer = Visualizer.IsChecked == true;
        if (!prefs.Capsule) prefs.HideIdle = HideIdle.IsChecked == true;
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
    void UpdateRestoreButton() => RestoreButton.Visibility = widget.ManuallyHidden ? Visibility.Visible : Visibility.Collapsed;
    void Restore(object sender, RoutedEventArgs e) => widget.RestoreCapsule();
    void OpenLibrary(object sender, RoutedEventArgs e) => widget.ShowSpotify();
    void Pause(object sender, RoutedEventArgs e) => SuspendRequested?.Invoke();
    void ExitApp(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
