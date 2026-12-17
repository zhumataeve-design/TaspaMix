using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using static TaspaMix.Loc;

namespace TaspaMix;

/// Таймер, колесо фортуны и титры поверх картинки на экране
public sealed class ScreenTools
{
    public event Action Changed;
    // Таймер
    public int TimerTotal = 60;
    public double TimerLeft = 60;
    public bool TimerRunning, TimerVisible;
    // Титры
    public string TitleMain = "", TitleSub = "";
    public bool TitleVisible;
    // Колесо
    public bool WheelVisible, Spinning;
    public string WheelResult = "";
    public List<string> WheelOptions => (AppModel.Shared.State.WheelText ?? "").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public readonly Grid Layer = new() { IsHitTestVisible = false };
    readonly Border titleBox, timerBox;
    readonly TextBlock titleMain, titleSub, timerText;
    readonly Grid wheelHost = new() { Width = 760, Height = 760, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
    readonly Canvas wheelCanvas = new() { Width = 700, Height = 700 };
    readonly RotateTransform wheelRotate = new(0, 350, 350);
    readonly TextBlock wheelResultText = new() { FontSize = 54, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 30), TextAlignment = TextAlignment.Center };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    DateTime last;

    public ScreenTools()
    {
        titleMain = new TextBlock { FontSize = 58, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
        titleSub = new TextBlock { FontSize = 34, Foreground = Theme.B(0xE8B54A) };
        titleBox = new Border
        {
            Background = new LinearGradientBrush(Theme.C(0x0B3B4C, 235), Theme.C(0x0D1B24, 215), 0),
            BorderBrush = Theme.B(0xE8B54A), BorderThickness = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(46, 22, 60, 22), Margin = new Thickness(90, 0, 90, 90),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0,
            Child = new StackPanel { Children = { titleMain, titleSub } }
        };
        timerText = new TextBlock { FontSize = 260, FontWeight = FontWeights.Bold, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI") };
        timerBox = new Border { Background = Theme.B(0x000000, 150), CornerRadius = new CornerRadius(30), Padding = new Thickness(60, 10, 60, 20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0, Child = timerText };
        wheelCanvas.RenderTransform = wheelRotate;
        var pointer = new Polygon { Points = new PointCollection { new(350, 40), new(325, -10), new(375, -10) }, Fill = Theme.B(0xE8B54A), Stroke = Brushes.White, StrokeThickness = 3 };
        var pointerCanvas = new Canvas { Width = 700, Height = 700 };
        pointerCanvas.Children.Add(pointer);
        wheelHost.Children.Add(new Grid { Width = 700, Height = 700, Children = { wheelCanvas, pointerCanvas } });
        var wheelGrid = new Grid { Children = { wheelHost, wheelResultText } };
        Layer.Children.Add(wheelGrid);
        Layer.Children.Add(timerBox);
        Layer.Children.Add(titleBox);
        timer.Tick += (_, _) => TickTimer();
        UpdateTimerText();
    }

    static void FadeTo(UIElement e, double to, double sec = 0.35) => e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromSeconds(sec)));

    // MARK: Титры

    public void ShowTitle(string main, string sub)
    {
        TitleMain = main; TitleSub = sub;
        titleMain.Text = main; titleSub.Text = sub; titleSub.Visibility = string.IsNullOrWhiteSpace(sub) ? Visibility.Collapsed : Visibility.Visible;
        TitleVisible = true; FadeTo(titleBox, 1);
        Changed?.Invoke();
    }
    public void HideTitle() { TitleVisible = false; FadeTo(titleBox, 0); Changed?.Invoke(); }
    public void ToggleTitle() { if (TitleVisible) HideTitle(); else if (!string.IsNullOrWhiteSpace(TitleMain)) ShowTitle(TitleMain, TitleSub); }

    // MARK: Таймер

    public void SetTimer(int seconds) { TimerTotal = Math.Max(1, seconds); TimerLeft = TimerTotal; UpdateTimerText(); Changed?.Invoke(); }
    public void ToggleTimer()
    {
        if (TimerRunning) { TimerRunning = false; timer.Stop(); }
        else
        {
            if (TimerLeft <= 0) TimerLeft = TimerTotal;
            TimerRunning = true; TimerVisible = true; last = DateTime.Now; timer.Start();
            ApplyTimerPlacement(); FadeTo(timerBox, 1);
        }
        Changed?.Invoke();
    }
    public void ResetTimer() { TimerRunning = false; timer.Stop(); TimerLeft = TimerTotal; UpdateTimerText(); Changed?.Invoke(); }
    public void ShowTimer(bool on) { TimerVisible = on; ApplyTimerPlacement(); FadeTo(timerBox, on ? 1 : 0); Changed?.Invoke(); }

    public void ApplyTimerPlacement()
    {
        bool corner = AppModel.Shared.Settings.TimerCorner;
        timerText.FontSize = corner ? 110 : 260;
        timerBox.HorizontalAlignment = corner ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        timerBox.VerticalAlignment = corner ? VerticalAlignment.Top : VerticalAlignment.Center;
        timerBox.Margin = corner ? new Thickness(0, 50, 60, 0) : new Thickness(0);
    }

    void TickTimer()
    {
        var now = DateTime.Now;
        TimerLeft -= (now - last).TotalSeconds; last = now;
        if (TimerLeft <= 0)
        {
            TimerLeft = 0; TimerRunning = false; timer.Stop();
            if (AppModel.Shared.Settings.TimerBeep) System.Media.SystemSounds.Exclamation.Play();
        }
        UpdateTimerText();
        Changed?.Invoke();
    }

    public string TimerString => Fmt.Time(Math.Ceiling(TimerLeft));
    void UpdateTimerText()
    {
        timerText.Text = TimerString;
        timerText.Foreground = TimerLeft <= 10 && TimerLeft < TimerTotal ? Theme.B(0xFF5A4E) : Brushes.White;
    }

    // MARK: Колесо

    static readonly uint[] WheelColors = { 0x2BB3D9, 0xE8B54A, 0xE0453A, 0x43C46B, 0x8E5BD9, 0xE07A2B, 0x2B7FD9, 0xD94A8C };

    void DrawWheel()
    {
        wheelCanvas.Children.Clear();
        var opts = WheelOptions;
        if (opts.Count == 0) return;
        double cx = 350, cy = 350, r = 340, step = 360.0 / opts.Count;
        for (int i = 0; i < opts.Count; i++)
        {
            double a0 = (i * step - 90) * Math.PI / 180, a1 = ((i + 1) * step - 90) * Math.PI / 180;
            var fig = new PathFigure { StartPoint = new Point(cx, cy), IsClosed = true };
            fig.Segments.Add(new LineSegment(new Point(cx + r * Math.Cos(a0), cy + r * Math.Sin(a0)), true));
            fig.Segments.Add(new ArcSegment(new Point(cx + r * Math.Cos(a1), cy + r * Math.Sin(a1)), new Size(r, r), 0, step > 180, SweepDirection.Clockwise, true));
            wheelCanvas.Children.Add(new System.Windows.Shapes.Path { Data = new PathGeometry(new[] { fig }), Fill = Theme.B(WheelColors[i % WheelColors.Length]), Stroke = Brushes.White, StrokeThickness = 3 });
            double mid = (i + 0.5) * step;
            var label = new TextBlock { Text = opts[i], FontSize = opts.Count > 10 ? 22 : 30, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Width = 230, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis };
            label.RenderTransform = new TransformGroup { Children = { new TranslateTransform(80, -20), new RotateTransform(mid - 90, 0, 0), new TranslateTransform(cx, cy) } };
            wheelCanvas.Children.Add(label);
        }
        wheelCanvas.Children.Add(new Ellipse { Width = 70, Height = 70, Fill = Theme.B(0x0D1B24), Stroke = Brushes.White, StrokeThickness = 4, Margin = new Thickness(cx - 35, cy - 35, 0, 0) });
    }

    public void ShowWheel(bool on)
    {
        WheelVisible = on;
        if (on) { DrawWheel(); wheelResultText.Text = ""; }
        FadeTo(wheelHost, on ? 1 : 0);
        if (!on) FadeTo(wheelResultText, 0);
        Changed?.Invoke();
    }

    public void Spin()
    {
        var opts = WheelOptions;
        if (opts.Count == 0 || Spinning) return;
        if (!WheelVisible) ShowWheel(true);
        Spinning = true; WheelResult = ""; wheelResultText.Opacity = 0;
        int pick = Random.Shared.Next(opts.Count);
        double step = 360.0 / opts.Count;
        double current = wheelRotate.Angle % 360;
        double targetInWheel = (pick + 0.5) * step;               // где сектор на колесе
        double to = current + 360 * 6 + ((360 - targetInWheel) - current % 360 + 360) % 360;
        var anim = new DoubleAnimation(current, to, TimeSpan.FromSeconds(5.5)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        anim.Completed += (_, _) =>
        {
            Spinning = false; WheelResult = opts[pick];
            wheelResultText.Text = opts[pick];
            wheelResultText.Background = Theme.B(0x000000, 160);
            FadeTo(wheelResultText, 1);
            if (AppModel.Shared.Settings.TimerBeep) System.Media.SystemSounds.Asterisk.Play();
            Changed?.Invoke();
        };
        wheelRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
        Changed?.Invoke();
    }

    public void HideAll() { HideTitle(); ShowTimer(false); ShowWheel(false); }
}
