using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using static TaspaMix.Loc;

namespace TaspaMix;

/// Один слой картинки: видео, фото, слайд-шоу, цвет или NDI
public sealed class ContentLayer
{
    public MediaItem Item;
    public Grid El = new() { Background = Brushes.Black };
    public MediaElement Media;
    public NdiReceiver Ndi;
    public DispatcherTimer PhotoTimer;
    public bool Ended;

    public void Dispose()
    {
        PhotoTimer?.Stop();
        try { Media?.Stop(); Media?.Close(); } catch { }
        Ndi?.Dispose();
    }
}

/// Preview / Program как в vMix: переходы, входы, чёрный экран, логотип, окно вывода на второй экран
public sealed class VideoController
{
    public const double W = 1920, H = 1080;
    readonly AppModel model;
    public readonly Grid ProgramRoot = new() { Width = W, Height = H, Background = Brushes.Black, ClipToBounds = true };
    readonly Grid contentHost = new();
    public readonly Grid SlideHost = new() { Visibility = Visibility.Collapsed };
    public readonly Image SlideImage = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    public readonly Canvas SlideCanvas = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
    readonly Grid logoLayer = new() { Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
    readonly Rectangle blackLayer = new() { Fill = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
    readonly Rectangle fadeLayer = new() { Fill = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
    public readonly ScreenTools Tools = new();

    public readonly Grid PreviewRoot = new() { Background = Brushes.Black, ClipToBounds = true };
    ContentLayer preview, program;
    public MediaItem PreviewItem => preview?.Item;
    public MediaItem ProgramItem => program?.Item;
    public bool BlackOn { get; private set; }
    public bool LogoOn { get; private set; }
    public bool ProgramMuted { get; private set; }
    public bool PreviewMuted { get; private set; } = true;
    public bool ProgramPaused { get; private set; }
    public event Action Changed;
    public string EndNote = "";

    public Window Output { get; private set; }
    public bool OutputOnSecondScreen { get; private set; }
    public Rect SlideRect { get; private set; } = new(0, 0, W, H);
    public Action<Point> OnSlideClick;
    public Func<Point, bool> SlideHitTest;

    public VideoController(AppModel model)
    {
        this.model = model;
        var logo = new Image { Source = LoadLogo(), Width = 900, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        logoLayer.Children.Add(logo);
        SlideHost.Children.Add(SlideImage);
        SlideHost.Children.Add(SlideCanvas);
        ProgramRoot.Children.Add(contentHost);
        ProgramRoot.Children.Add(SlideHost);
        ProgramRoot.Children.Add(Tools.Layer);
        ProgramRoot.Children.Add(logoLayer);
        ProgramRoot.Children.Add(fadeLayer);
        ProgramRoot.Children.Add(blackLayer);
        Tools.Changed += () => Changed?.Invoke();
    }

    public static BitmapImage LoadLogo()
    {
        try { var b = new BitmapImage(new Uri("pack://application:,,,/Resources/taspaMIX-logo.png")); b.Freeze(); return b; } catch { return null; }
    }

    // MARK: Окно вывода

    public void ShowOutput()
    {
        if (Output != null) { if (!Output.IsVisible) Output.Show(); return; }
        var display = Displays.Output(model.Settings.OutputDisplay);
        var vb = new Viewbox { Stretch = Stretch.Uniform, Child = ProgramRoot };
        Output = new Window
        {
            Title = display == null ? L("taspaMIX — вывод (второй экран не подключён, тестовое окно)") : "taspaMIX — output",
            Background = Brushes.Black, Content = vb, ShowActivated = false,
            Icon = Application.Current.MainWindow?.Icon,
        };
        if (display != null)
        {
            OutputOnSecondScreen = true;
            var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);
            Output.WindowStyle = WindowStyle.None; Output.ResizeMode = ResizeMode.NoResize; Output.Topmost = true;
            Output.Left = display.Bounds.Left / dpi.DpiScaleX; Output.Top = display.Bounds.Top / dpi.DpiScaleY;
            Output.Width = display.Bounds.Width / dpi.DpiScaleX; Output.Height = display.Bounds.Height / dpi.DpiScaleY;
            Output.Loaded += (_, _) => Output.WindowState = WindowState.Maximized;
            Output.Cursor = Cursors.None;
        }
        else
        {
            OutputOnSecondScreen = false;
            Output.Width = 800; Output.Height = 480;
            Output.Left = SystemParameters.WorkArea.Right - 820; Output.Top = SystemParameters.WorkArea.Bottom - 500;
        }
        vb.MouseLeftButtonDown += (_, e) => { var p = e.GetPosition(ProgramRoot); ClickProgram(p); };
        vb.MouseMove += (_, e) =>
        {
            if (!SlideHost.IsVisible || SlideHitTest == null) return;
            var n = ToSlide(e.GetPosition(ProgramRoot));
            Output.Cursor = n is Point q && SlideHitTest(q) ? Cursors.Hand : (OutputOnSecondScreen ? Cursors.None : Cursors.Arrow);
        };
        Output.Closing += (_, e) => { if (!App.Quitting) { e.Cancel = true; Output.Hide(); Changed?.Invoke(); } };
        Output.Show();
        Changed?.Invoke();
    }

    public void ToggleOutput() { if (Output?.IsVisible == true) Output.Hide(); else ShowOutput(); Changed?.Invoke(); }
    public void RecreateOutput()
    {
        if (Output != null) { App.Quitting = true; Output.Close(); App.Quitting = false; (Output.Content as Viewbox).Child = null; Output = null; }
        ShowOutput();
    }

    /// Клик по картинке эфира (в окне вывода или по монитору в программе); p — в координатах 1920×1080
    public void ClickProgram(Point p)
    {
        if (!SlideHost.IsVisible) return;
        if (ToSlide(p) is Point n) OnSlideClick?.Invoke(n);
    }

    public Point? ToSlide(Point p)
    {
        var r = SlideRect;
        if (!r.Contains(p)) return null;
        return new Point((p.X - r.X) / r.Width, (p.Y - r.Y) / r.Height);
    }

    // MARK: Слои

    ContentLayer CreateLayer(MediaItem item, bool forPreview, double start = 0)
    {
        var L = new ContentLayer { Item = item };
        switch (item.InputKind)
        {
            case InputKind.video:
                var m = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Uniform, IsMuted = forPreview ? PreviewMuted : ProgramMuted, Volume = 1 };
                m.Source = new Uri(item.Path);
                m.MediaOpened += (_, _) =>
                {
                    if (start > 0) m.Position = TimeSpan.FromSeconds(start);
                    if (forPreview) { m.Play(); m.Pause(); }
                    Changed?.Invoke();
                };
                m.MediaEnded += (_, _) => { if (!forPreview) VideoEnded(L); else { m.Pause(); m.Position = TimeSpan.Zero; } };
                m.MediaFailed += (_, e) => model.SetStatus(L_("Не удалось открыть «{0}»: {1}", item.Name, e.ErrorException?.Message));
                L.Media = m; L.El.Children.Add(m);
                m.Play();
                if (forPreview) m.Pause();
                break;
            case InputKind.photo:
                L.El.Children.Add(new Image { Source = LoadImage(item.Path), Stretch = Stretch.Uniform });
                break;
            case InputKind.photos:
                var files = PhotoFiles(item.Payload);
                var a = new Image { Stretch = Stretch.Uniform }; var b = new Image { Stretch = Stretch.Uniform, Opacity = 0 };
                L.El.Children.Add(a); L.El.Children.Add(b);
                int idx = 0;
                if (files.Count > 0) a.Source = LoadImage(files[0]);
                if (!forPreview && files.Count > 1)
                {
                    bool front = true;
                    L.PhotoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(1, model.Settings.PhotoInterval)) };
                    L.PhotoTimer.Tick += (_, _) =>
                    {
                        idx = (idx + 1) % files.Count;
                        var show = front ? b : a; var hide = front ? a : b; front = !front;
                        show.Source = LoadImage(files[idx]);
                        show.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(1)));
                        hide.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(1)));
                    };
                    L.PhotoTimer.Start();
                }
                break;
            case InputKind.color:
                L.El.Background = new SolidColorBrush(Theme.C(Convert.ToUInt32(item.Payload, 16)));
                break;
            case InputKind.ndi:
                var img = new Image { Stretch = Stretch.Uniform };
                L.El.Children.Add(img);
                var note = Theme.T(L_("нет сигнала"), 40, Theme.Muted); note.HorizontalAlignment = HorizontalAlignment.Center;
                L.El.Children.Add(note);
                L.Ndi = new NdiReceiver(item.Payload, withAudio: !forPreview);
                L.Ndi.Muted = forPreview || ProgramMuted;
                L.Ndi.Frame += bmp => { img.Source = bmp; note.Visibility = Visibility.Collapsed; };
                break;
        }
        return L;
    }

    static string L_(string s, params object[] a) => Loc.L(s, a);

    public static List<string> PhotoFiles(string dir)
    {
        try { return Directory.EnumerateFiles(dir).Where(f => Formats.Image.Contains(Formats.Ext(f))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch { return new(); }
    }

    public static BitmapImage LoadImage(string path, int decodeWidth = 1920)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = decodeWidth; b.UriSource = new Uri(path); b.EndInit(); b.Freeze();
            return b;
        }
        catch { return null; }
    }

    // MARK: Preview

    public void Load(MediaItem item, bool toPreview = true)
    {
        if (item == null) return;
        if (!item.Exists) { model.SetStatus(L_("Файл не найден: {0}", item.Name)); return; }
        if (!toPreview) { TakeItem(item, model.Settings.Transition); return; }
        preview?.Dispose();
        PreviewRoot.Children.Clear();
        preview = CreateLayer(item, forPreview: true);
        PreviewRoot.Children.Add(preview.El);
        model.SelectedVideo = item.Path;
        if (item.InputKind == InputKind.video) model.SetStatus(L_("Видео в Preview. Поставь позицию и нажми «НА ЭКРАН» (Enter)."));
        Changed?.Invoke();
    }

    public double PreviewPosition { get => preview?.Media?.Position.TotalSeconds ?? 0; set { if (preview?.Media != null) preview.Media.Position = TimeSpan.FromSeconds(value); } }
    public double PreviewDuration => preview?.Media?.NaturalDuration.HasTimeSpan == true ? preview.Media.NaturalDuration.TimeSpan.TotalSeconds : 0;
    public bool PreviewPlaying;
    public void PreviewPlayPause()
    {
        if (preview?.Media == null) return;
        if (PreviewPlaying) preview.Media.Pause(); else preview.Media.Play();
        PreviewPlaying = !PreviewPlaying; Changed?.Invoke();
    }
    public void TogglePreviewMute() { PreviewMuted = !PreviewMuted; if (preview?.Media != null) preview.Media.IsMuted = PreviewMuted; Changed?.Invoke(); }

    // MARK: Эфир

    /// Вывести Preview на экран
    public void Take(Transition t)
    {
        if (preview == null) { model.SetStatus(L_("Сначала загрузи видео в Preview (двойной клик по видео)")); return; }
        double pos = PreviewPosition;
        TakeItem(preview.Item, t, pos);
    }

    public void TakeItem(MediaItem item, Transition t, double start = 0)
    {
        if (item == null || !item.Exists) return;
        ShowOutput();
        if (model.Slides?.Active == true) model.Slides.Stop();
        var layer = CreateLayer(item, forPreview: false, start);
        var old = program;
        program = layer;
        ProgramPaused = false;
        EndNote = "";
        if (LogoOn) ToggleLogo();
        double d = Math.Max(0.05, model.Settings.TransitionDuration);
        switch (t)
        {
            case Transition.cut:
                contentHost.Children.Add(layer.El);
                Remove(old);
                break;
            case Transition.dissolve:
                layer.El.Opacity = 0;
                contentHost.Children.Add(layer.El);
                var an = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(d));
                an.Completed += (_, _) => Remove(old);
                layer.El.BeginAnimation(UIElement.OpacityProperty, an);
                break;
            default:
                var down = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(d / 2));
                down.Completed += (_, _) =>
                {
                    contentHost.Children.Add(layer.El);
                    Remove(old);
                    fadeLayer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromSeconds(d / 2)));
                };
                fadeLayer.BeginAnimation(UIElement.OpacityProperty, down);
                break;
        }
        if (item.InputKind == InputKind.video)
        {
            if (model.Settings.FadeMusicOnVideo && model.IsPlaying && !ProgramMuted) model.Fade();
            model.SetStatus(L_("Видео выведено на экран"));
        }
        Changed?.Invoke();
    }

    void Remove(ContentLayer l)
    {
        if (l == null) return;
        l.Dispose();
        contentHost.Children.Remove(l.El);
    }

    void VideoEnded(ContentLayer l)
    {
        if (l != program || l.Media == null) return;
        if (model.Settings.VideoLoop.Contains(l.Item.Path)) { l.Media.Position = TimeSpan.Zero; l.Media.Play(); return; }
        l.Ended = true;
        switch (model.Settings.VideoEnd)
        {
            case VideoEndBehavior.logo: ToggleLogo(true); EndNote = L_("Видео закончилось • логотип"); break;
            case VideoEndBehavior.freeze: EndNote = L_("Видео закончилось • стоп-кадр"); break;
            default:
                var a = new DoubleAnimation(0, TimeSpan.FromSeconds(0.6));
                l.El.BeginAnimation(UIElement.OpacityProperty, a);
                EndNote = L_("Видео закончилось • чёрный экран");
                break;
        }
        Changed?.Invoke();
    }

    public double ProgramPosition => program?.Media?.Position.TotalSeconds ?? 0;
    public double ProgramDuration => program?.Media?.NaturalDuration.HasTimeSpan == true ? program.Media.NaturalDuration.TimeSpan.TotalSeconds : 0;

    public void ToggleProgramPause()
    {
        if (program?.Media == null) return;
        if (ProgramPaused) program.Media.Play(); else program.Media.Pause();
        ProgramPaused = !ProgramPaused; Changed?.Invoke();
    }

    public void ToggleProgramMute()
    {
        ProgramMuted = !ProgramMuted;
        if (program?.Media != null) program.Media.IsMuted = ProgramMuted;
        if (program?.Ndi != null) program.Ndi.Muted = ProgramMuted;
        Changed?.Invoke();
    }

    public void ClearProgram()
    {
        var old = program; program = null;
        if (old != null)
        {
            var a = new DoubleAnimation(0, TimeSpan.FromSeconds(0.4));
            a.Completed += (_, _) => Remove(old);
            old.El.BeginAnimation(UIElement.OpacityProperty, a);
        }
        Changed?.Invoke();
    }

    public void ToggleBlack(bool? on = null)
    {
        BlackOn = on ?? !BlackOn;
        blackLayer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(BlackOn ? 1 : 0, TimeSpan.FromSeconds(0.4)));
        if (BlackOn) ShowOutput();
        Changed?.Invoke();
    }

    public void ToggleLogo(bool? on = null)
    {
        LogoOn = on ?? !LogoOn;
        logoLayer.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(LogoOn ? 1 : 0, TimeSpan.FromSeconds(0.5)));
        if (LogoOn) ShowOutput();
        Changed?.Invoke();
    }

    public void StopAll()
    {
        ClearProgram();
        Tools.HideAll();
        model.Slides?.Stop();
        if (BlackOn) ToggleBlack(false);
    }

    public string ProgramTitle
    {
        get
        {
            if (model.Slides?.Active == true) return L_("СЛАЙДЫ");
            var it = program?.Item;
            if (it == null) return L_("Нет активного вывода");
            return it.InputKind switch
            {
                InputKind.color => L_("ЦВЕТ • {0}", ColorInputs.Title(it.Payload)),
                InputKind.photo => L_("ФОТО • {0}", it.Name),
                InputKind.photos => L_("СЛАЙД-ШОУ • {0} фото, по {1} с", PhotoFiles(it.Payload).Count, model.Settings.PhotoInterval),
                _ => it.Name + (EndNote.Length > 0 ? " — " + EndNote : "")
            };
        }
    }

    // MARK: Слайды (их рисует SlideShow)

    public void ShowSlide(BitmapSource img)
    {
        ShowOutput();
        double ar = img.PixelWidth / (double)Math.Max(1, img.PixelHeight);
        double w = W, h = W / ar;
        if (h > H) { h = H; w = H * ar; }
        SlideRect = new Rect((W - w) / 2, (H - h) / 2, w, h);
        SlideImage.Source = img;
        foreach (FrameworkElement e in new FrameworkElement[] { SlideImage, SlideCanvas })
        {
            e.Width = w; e.Height = h; e.Margin = new Thickness(SlideRect.X, SlideRect.Y, 0, 0);
        }
        SlideHost.Visibility = Visibility.Visible;
        if (LogoOn) ToggleLogo(false);
        Changed?.Invoke();
    }

    public void HideSlide()
    {
        SlideHost.Visibility = Visibility.Collapsed;
        SlideImage.Source = null;
        SlideCanvas.Children.Clear();
        Changed?.Invoke();
    }

    public void Shutdown()
    {
        preview?.Dispose(); program?.Dispose();
        App.Quitting = true;
        Output?.Close();
    }
}
