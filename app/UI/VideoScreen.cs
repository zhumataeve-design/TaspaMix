using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using static TaspaMix.Loc;
using static TaspaMix.Theme;

namespace TaspaMix;

/// Таймер, колесо, титры — панель управления
public sealed class ToolsPanel : Border
{
    readonly AppModel m;
    ScreenTools Tools => m.Video.Tools;
    readonly Grid body = new();
    int tab;
    readonly Button[] tabBtns = new Button[3];
    readonly TextBlock timerText = T("01:00", 40, weight: FontWeights.Bold);
    readonly Button timerStart;
    readonly TextBox wheelBox = new() { AcceptsReturn = true, Height = 110, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock wheelResult = T("", 14, Theme.Gold, FontWeights.Bold);
    readonly TextBox titleMain = new(), titleSub = new();
    readonly StackPanel presets = new();
    readonly Button titleBtn, wheelShow;

    public ToolsPanel(AppModel m)
    {
        this.m = m;
        string[] names = { L("Таймер"), L("Колесо"), L("Титры") };
        for (int i = 0; i < 3; i++) { int k = i; tabBtns[i] = Btn(names[i], () => { tab = k; Build(); }, size: 11); }
        timerStart = Btn(L("Старт"), () => Tools.ToggleTimer(), Live, Brushes.White);
        wheelBox.Text = string.IsNullOrWhiteSpace(m.State.WheelText) ? L("Спеть песню\nТанец с ведущим\nТост за молодых\nКомплимент соседу\nКонкурс-сюрприз\nПриз!") : m.State.WheelText;
        m.State.WheelText = wheelBox.Text;
        wheelBox.TextChanged += (_, _) => { m.State.WheelText = wheelBox.Text; m.ScheduleSave(); };
        titleBtn = Btn(L("Показать титр"), ToggleTitle, Accent, Brushes.White);
        wheelShow = Btn(L("Показать колесо"), () => Tools.ShowWheel(!Tools.WheelVisible));
        Child = Rows((Row(4, tabBtns), Auto), (body, Star()));
        body.Margin = new Thickness(0, 8, 0, 0);
        Background = Theme.Panel; BorderBrush = Theme.Border; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(8); Padding = new Thickness(10);
        Build();
    }

    void ToggleTitle()
    {
        if (Tools.TitleVisible) Tools.HideTitle();
        else if (!string.IsNullOrWhiteSpace(titleMain.Text))
        {
            Tools.ShowTitle(titleMain.Text.Trim(), titleSub.Text.Trim());
            var line = titleMain.Text.Trim() + (titleSub.Text.Trim().Length > 0 ? "\n" + titleSub.Text.Trim() : "");
            m.State.TitlePresets.Remove(line); m.State.TitlePresets.Insert(0, line);
            if (m.State.TitlePresets.Count > 12) m.State.TitlePresets.RemoveAt(12);
            m.ScheduleSave(); Build();
        }
    }

    void Build()
    {
        for (int i = 0; i < 3; i++) tabBtns[i].Background = i == tab ? Theme.AccentDim : Theme.Raised;
        body.Children.Clear();
        UIElement content;
        if (tab == 0)
        {
            var presetsRow = new WrapPanel();
            foreach (var (s, t) in new[] { (30, L("{0} с", 30)), (60, L("{0} мин", 1)), (120, L("{0} мин", 2)), (180, L("{0} мин", 3)), (300, L("{0} мин", 5)) })
            { int sec = s; var b = Btn(t, () => Tools.SetTimer(sec), size: 11, pad: new Thickness(7, 3, 7, 3)); b.Margin = new Thickness(0, 0, 4, 4); presetsRow.Children.Add(b); }
            content = Col(8, timerText, presetsRow,
                Row(6, timerStart, Btn(L("Сброс"), () => Tools.ResetTimer()), Btn(L("Показать"), () => Tools.ShowTimer(!Tools.TimerVisible))),
                Check(L("В углу поверх видео"), m.Settings.TimerCorner, v => { m.Settings.TimerCorner = v; Tools.ApplyTimerPlacement(); m.ScheduleSave(); }),
                Check(L("Звук в конце"), m.Settings.TimerBeep, v => { m.Settings.TimerBeep = v; m.ScheduleSave(); }));
        }
        else if (tab == 1)
        {
            content = Col(6, Caps(L("Варианты — каждый с новой строки")), wheelBox, Row(6, Btn(L("КРУТИТЬ"), () => Tools.Spin(), Gold, Brushes.Black, bold: true), wheelShow), Row(6, T(L("Выпало:"), 12, Theme.Muted), wheelResult));
        }
        else
        {
            presets.Children.Clear();
            foreach (var p in m.State.TitlePresets)
            {
                var parts = p.Split('\n');
                var b = Btn(T(parts[0], 11), () => { titleMain.Text = parts[0]; titleSub.Text = parts.Length > 1 ? parts[1] : ""; }, size: 11, pad: new Thickness(6, 2, 6, 2));
                b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 3);
                presets.Children.Add(b);
            }
            content = Col(6, T(L("Главная строка (например: Айбек & Аружан)"), 11, Theme.Muted), titleMain, T(L("Вторая строка (например: 31 октября 2026)"), 11, Theme.Muted), titleSub,
                Row(6, titleBtn, Btn(L("Обновить"), () => { if (Tools.TitleVisible) Tools.ShowTitle(titleMain.Text.Trim(), titleSub.Text.Trim()); })),
                T(L("Титр появляется внизу экрана поверх видео или слайдов."), 11, Theme.Muted, wrap: TextWrapping.Wrap),
                m.State.TitlePresets.Count > 0 ? Caps(L("СОХРАНЁННЫЕ")) : null, new ScrollViewer { Content = presets, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
        body.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Refresh();
    }

    public void Refresh()
    {
        timerText.Text = Tools.TimerString;
        timerText.Foreground = Tools.TimerLeft <= 10 && Tools.TimerLeft < Tools.TimerTotal ? Theme.Live : Theme.Text;
        timerStart.Content = T(Tools.TimerRunning ? L("Пауза") : L("Старт"), 12, Brushes.White, FontWeights.Bold);
        wheelResult.Text = Tools.Spinning ? L("Крутится…") : Tools.WheelResult;
        titleBtn.Content = T(Tools.TitleVisible ? L("Убрать титр") : L("Показать титр"), 12, Brushes.White, FontWeights.SemiBold);
        wheelShow.Background = Tools.WheelVisible ? Theme.AccentDim : Theme.Raised;
    }
}

/// «Видео» как vMix: Preview | переходы | Program, плитки-входы, таймер/колесо/титры
public sealed class VideoScreen : Grid
{
    readonly AppModel m;
    VideoController V => m.Video;
    readonly WrapPanel tiles = new();
    readonly TextBlock previewTitle = T("", 12, Theme.Muted), programTitle = T("", 12, Theme.Muted), previewTime = T("", 11, Theme.Muted), programTime = T("", 11, Theme.Muted);
    readonly Slider scrub = new() { Minimum = 0, Maximum = 1, Focusable = false };
    readonly Button pauseBtn, muteBtn, previewMute, previewPlay, blackBtn, logoBtn;
    readonly Button[] transBtns = new Button[3];
    readonly Slider durSlider;
    readonly TextBlock durText = T("", 11, Theme.Muted);
    public readonly ToolsPanel Tools;
    bool scrubbing;
    string tilesKey = "";

    public VideoScreen(AppModel m)
    {
        this.m = m;
        Tools = new ToolsPanel(m);
        var previewBox = new Grid { Width = VideoController.W, Height = VideoController.H, Background = Brushes.Black };
        V.PreviewRoot.Width = VideoController.W; V.PreviewRoot.Height = VideoController.H;
        previewBox.Children.Add(V.PreviewRoot);
        var hint = T(L("Кликни по плитке внизу\nили перетащи видео сюда"), 60, Theme.Muted, wrap: TextWrapping.Wrap);
        hint.TextAlignment = TextAlignment.Center; hint.HorizontalAlignment = HorizontalAlignment.Center; hint.IsHitTestVisible = false;
        previewBox.Children.Add(hint);
        V.Changed += () => hint.Visibility = V.PreviewItem == null ? Visibility.Visible : Visibility.Collapsed;
        var previewView = new Border { Background = Brushes.Black, Child = new Viewbox { Child = previewBox }, BorderBrush = Theme.Green, BorderThickness = new Thickness(2), AllowDrop = true };
        previewView.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) { m.Import(f); var it = m.Item(f[0]); if (it != null) V.Load(it); } e.Handled = true; };
        scrub.PreviewMouseLeftButtonDown += (_, _) => scrubbing = true;
        scrub.PreviewMouseLeftButtonUp += (_, _) => { scrubbing = false; V.PreviewPosition = scrub.Value; };
        scrub.ValueChanged += (_, e) => { if (scrubbing) V.PreviewPosition = e.NewValue; };
        previewPlay = Btn("▶", V.PreviewPlayPause, size: 11);
        previewMute = Btn("🔇", V.TogglePreviewMute, size: 11, tip: L("Звук Preview (слышен только тебе через выход Mac)").Replace(" через выход Mac", "").Replace(" through the Mac output", ""));
        var preview = Rows((Row(6, Caps("PREVIEW", Theme.Green), previewTitle), Auto), (previewView, Star()), (Cols((previewPlay, Auto), (scrub, Star()), (previewTime, Auto), (previewMute, Auto)), Auto));

        var program = ProgramMonitor.Create(V, true);
        ((Border)program).BorderBrush = Theme.Live; ((Border)program).BorderThickness = new Thickness(2);
        pauseBtn = Btn("⏸", V.ToggleProgramPause, size: 11, tip: L("Пауза / продолжить видео на экране"));
        muteBtn = Btn("🔊", V.ToggleProgramMute, size: 11, tip: L("Звук видео на экране"));
        var programCol = Rows((Row(6, Caps(L("НА ЭКРАНЕ"), Theme.Live), programTitle), Auto), (program, Star()),
            (Cols((Row(6, pauseBtn, Btn("⏹", V.ClearProgram, size: 11, tip: L("Убрать с экрана")), muteBtn, programTime), Star()), (Btn(L("Открыть вывод"), V.ToggleOutput, size: 11), Auto)), Auto));

        string[] tn = { "CUT", "FADE", "DISSOLVE" };
        for (int i = 0; i < 3; i++)
        {
            var t = (Transition)i;
            transBtns[i] = Btn(tn[i], () => { m.Settings.Transition = t; m.ScheduleSave(); V.Take(t); }, i == 0 ? Live : Raised, Brushes.White, 13, L("Вывести Preview на экран переходом «{0}»", tn[i]), new Thickness(10, 8, 10, 8), true);
        }
        durSlider = Slider(0.2, 3, m.Settings.TransitionDuration, v => { m.Settings.TransitionDuration = Math.Round(v, 1); durText.Text = $"{m.Settings.TransitionDuration:0.0}s"; m.ScheduleSave(); }, 90);
        durText.Text = $"{m.Settings.TransitionDuration:0.0}s";
        blackBtn = Btn(L("ЧЁРНЫЙ"), () => V.ToggleBlack(), tip: L("Чёрный экран (B)"));
        logoBtn = Btn(L("ЛОГОТИП"), () => V.ToggleLogo(), tip: L("Логотип на экран (M)"));
        var mid = Col(6, transBtns[0], transBtns[1], transBtns[2], Row(4, durSlider, durText), new Border { Height = 6 }, blackBtn, logoBtn,
            Caps(L("ПОВЕРХ")), Btn(L("1  Титр"), () => Tools.Dispatcher.Invoke(() => m.Video.Tools.ToggleTitle()), size: 11),
            Btn(L("2  Таймер"), () => m.Video.Tools.ToggleTimer(), size: 11), Btn(L("3  Колесо"), () => m.Video.Tools.Spin(), size: 11));

        var top = Cols((preview, Star()), (new Border { Width = 8 }, Auto), (mid, Px(130)), (new Border { Width = 8 }, Auto), (programCol, Star()));

        var addInput = Btn(L("Добавить вход") + " ▾", null);
        addInput.Click += (_, _) => AddInputMenu(addInput);
        var inputsHead = Cols((Row(8, Caps(L("ВХОДЫ"), Theme.Accent), T(L("клик — в Preview · двойной клик — на экран"), 11, Theme.Muted)), Star()), (addInput, Auto));
        var tilesScroll = new ScrollViewer { Content = tiles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AllowDrop = true };
        tilesScroll.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) m.Import(f); e.Handled = true; };
        var inputs = Card(Rows((inputsHead, Auto), (tilesScroll, Star())));
        var bottom = Cols((inputs, Star()), (new Border { Width = 8 }, Auto), (Tools, Px(300)));

        var root = Rows((Card(top), Star(1.25)), (new Border { Height = 8 }, Auto), (bottom, Star(1)));
        Children.Add(root);
        NdiFinder.Shared.Changed += () => { };
    }

    void AddInputMenu(Button anchor)
    {
        var cm = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        cm.Items.Add(Item(L("Видео или фото…"), () =>
        {
            var d = new OpenFileDialog { Multiselect = true, Filter = "Video/Photo|*.mp4;*.mov;*.m4v;*.wmv;*.avi;*.mkv;*.jpg;*.jpeg;*.png;*.bmp;*.gif|*.*|*.*" };
            if (d.ShowDialog() == true) m.Import(d.FileNames);
        }));
        cm.Items.Add(Item(L("Папка с фото (слайд-шоу)…"), () =>
        {
            var d = new OpenFolderDialog { Title = L("Папка с фото для слайд-шоу") };
            if (d.ShowDialog() != true) return;
            if (VideoController.PhotoFiles(d.FolderName).Count == 0) { m.SetStatus(L("В папке «{0}» нет фото", Path.GetFileName(d.FolderName))); return; }
            AddVirtual("photos:" + d.FolderName);
        }));
        var colors = new MenuItem { Header = L("Цвет") };
        foreach (var (hex, title) in ColorInputs.All) { var h = hex; colors.Items.Add(Item(L(title), () => AddVirtual("color:" + h))); }
        cm.Items.Add(colors);
        var ndi = new MenuItem { Header = "NDI" };
        if (!NdiLib.Shared.IsAvailable)
        {
            ndi.Items.Add(Item(L("NDI не установлен на этом Mac").Replace("Mac", "компьютере").Replace("this computer", "this PC"), null, false));
            ndi.Items.Add(Item(L("Скачать NDI Tools (бесплатно)…"), () => Open("https://ndi.video/tools/")));
        }
        else
        {
            NdiFinder.Shared.Start();
            if (NdiFinder.Shared.Sources.Count == 0) ndi.Items.Add(Item(NdiFinder.Shared.Searching ? L("Ищу источники в сети…") : L("Источников NDI в сети не найдено"), null, false));
            foreach (var s in NdiFinder.Shared.Sources) { var n = s; ndi.Items.Add(Item(s, () => AddVirtual("ndi:" + n))); }
        }
        cm.Items.Add(ndi);
        cm.IsOpen = true;
    }

    public static void Open(string url) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    void AddVirtual(string path)
    {
        if (m.Item(path) == null) m.State.Items.Add(new MediaItem { Path = path, Kind = MediaKind.video });
        m.SetStatus(L("Вход добавлен: {0}", m.Item(path).Name));
        m.Touch();
    }

    public void Refresh()
    {
        var items = m.Videos.ToList();
        var key = string.Join("|", items.Select(i => i.Path)) + V.PreviewItem?.Path + V.ProgramItem?.Path + string.Join(",", m.Settings.VideoLoop);
        if (key != tilesKey)
        {
            tilesKey = key;
            tiles.Children.Clear();
            int n = 1;
            foreach (var it in items) tiles.Children.Add(Tile(it, n++));
            if (items.Count == 0) tiles.Children.Add(T(L("Перетащи сюда видео (MP4, MOV). MKV и AVI переведутся сами, если установлен ffmpeg."), 12, Theme.Muted, wrap: TextWrapping.Wrap));
        }
        previewTitle.Text = V.PreviewItem?.Name ?? L("источник не выбран");
        programTitle.Text = V.ProgramTitle;
        for (int i = 0; i < 3; i++) transBtns[i].BorderBrush = (int)m.Settings.Transition == i ? Theme.Accent : Theme.Border;
        blackBtn.Background = V.BlackOn ? Theme.Live : Theme.Raised;
        logoBtn.Background = V.LogoOn ? Theme.Gold : Theme.Raised;
        pauseBtn.Content = T(V.ProgramPaused ? "▶" : "⏸", 11);
        muteBtn.Content = T(V.ProgramMuted ? "🔇" : "🔊", 11);
        previewMute.Content = T(V.PreviewMuted ? "🔇" : "🔊", 11);
        previewPlay.Content = T(V.PreviewPlaying ? "⏸" : "▶", 11);
        Tools.Refresh();
    }

    Border Tile(MediaItem it, int n)
    {
        bool live = V.ProgramItem?.Path == it.Path, prev = V.PreviewItem?.Path == it.Path;
        FrameworkElement thumb = it.InputKind switch
        {
            InputKind.color => new Border { Background = new SolidColorBrush(Theme.C(Convert.ToUInt32(it.Payload, 16))) },
            InputKind.photo => new Image { Source = VideoController.LoadImage(it.Path, 240), Stretch = Stretch.UniformToFill },
            InputKind.photos => new Image { Source = VideoController.PhotoFiles(it.Payload).FirstOrDefault() is string f ? VideoController.LoadImage(f, 240) : null, Stretch = Stretch.UniformToFill },
            InputKind.ndi => new Border { Background = Theme.B(0x1A2A55), Child = T("NDI", 22, Brushes.White, FontWeights.Bold) },
            _ => new Border { Background = Theme.B(0x0A161D), Child = T("🎬", 26) }
        };
        if (thumb is Border bt && bt.Child is TextBlock tb) tb.HorizontalAlignment = HorizontalAlignment.Center;
        string badge = it.InputKind switch
        {
            InputKind.photo => L("фото"), InputKind.photos => L("{0} фото", VideoController.PhotoFiles(it.Payload).Count),
            InputKind.color => L("цвет"), InputKind.ndi => NdiFinder.Shared.Sources.Contains(it.Payload) ? L("в сети") : L("нет сигнала"),
            _ => Fmt.Time(it.Duration)
        };
        var loopOn = m.Settings.VideoLoop.Contains(it.Path);
        var loop = it.InputKind == InputKind.video ? Btn("⟳", () => { if (loopOn) m.Settings.VideoLoop.Remove(it.Path); else m.Settings.VideoLoop.Add(it.Path); m.Touch(); }, loopOn ? Theme.AccentDim : Theme.Raised, size: 10, tip: loopOn ? L("Не крутить по кругу") : L("Крутить по кругу"), pad: new Thickness(5, 1, 5, 1)) : null;
        var head = Cols((T($"{n}  {it.Name}", 11, weight: FontWeights.SemiBold), Star()), (T(badge, 10, Theme.Muted), Auto));
        var thumbBox = new Grid { Height = 72, ClipToBounds = true, Children = { thumb } };
        if (live) thumbBox.Children.Add(new Border { Background = Theme.Live, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(4, 1, 4, 1), Child = T(L("ЭФИР"), 9, Brushes.White, FontWeights.Bold) });
        var card = new Border
        {
            Width = 160, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand,
            Background = Theme.Raised, BorderThickness = new Thickness(2), BorderBrush = live ? Theme.Live : prev ? Theme.Green : Theme.Border,
            Child = Col(4, head, thumbBox, loop != null ? Row(4, loop) : null),
            ToolTip = it.Name
        };
        card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) V.TakeItem(it, m.Settings.Transition); else V.Load(it); };
        var cm = new ContextMenu();
        cm.Items.Add(Item(L("В Preview"), () => V.Load(it)));
        cm.Items.Add(Item(L("Сразу на экран"), () => V.TakeItem(it, m.Settings.Transition)));
        cm.Items.Add(Item(L("Добавить в сценарий"), () => m.AddToRundown(it)));
        cm.Items.Add(Item(L("Убрать из входов"), () => m.RemoveFromLibrary(new[] { it.Path })));
        card.ContextMenu = cm;
        return card;
    }

    public void Tick()
    {
        double d = V.PreviewDuration;
        scrub.Maximum = Math.Max(0.1, d);
        if (!scrubbing) scrub.Value = Math.Min(scrub.Maximum, V.PreviewPosition);
        previewTime.Text = d > 0 ? Fmt.Time(V.PreviewPosition) + " / " + Fmt.Time(d) : "";
        double pd = V.ProgramDuration;
        programTime.Text = pd > 0 ? Fmt.Time(V.ProgramPosition) + " / " + Fmt.Time(pd) + "   " + L("осталось {0}", Fmt.Time(pd - V.ProgramPosition)) : "";
    }
}
