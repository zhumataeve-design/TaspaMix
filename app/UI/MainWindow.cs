using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using static TaspaMix.Loc;
using static TaspaMix.Theme;

namespace TaspaMix;

public sealed class MainWindow : Window
{
    readonly AppModel m;
    readonly MusicScreen music;
    readonly VideoScreen video;
    readonly GamesScreen games;
    readonly RundownScreen rundown;
    readonly PadsPanel pads;
    readonly Button[] tabBtns = new Button[4];
    readonly TextBlock status = T("", 12, Theme.Muted), screenNote = T("", 11, Theme.Muted);
    readonly Border trialBadge = new() { CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 3, 8, 3), Cursor = Cursors.Hand };
    readonly Button padsBtn, liveBadge;
    readonly Grid content = new();
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(120) };

    public MainWindow(AppModel model)
    {
        m = model;
        Title = "taspaMIX";
        Width = 1400; Height = 900; MinWidth = 1100; MinHeight = 700;
        Background = Theme.Bg;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Resources/AppIcon.ico")); } catch { }
        AllowDrop = true;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        music = new MusicScreen(m);
        video = new VideoScreen(m);
        games = new GamesScreen(m);
        rundown = new RundownScreen(m);
        pads = new PadsPanel(m);
        foreach (var s in new UIElement[] { music, video, games, rundown }) content.Children.Add(s);

        // Шапка
        var logo = new Image { Source = VideoController.LoadLogo(), Height = 38, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 14, 0) };
        string[] names = { "♫  " + L("Музыка"), "🎬  " + L("Видео"), "🏆  " + L("Игры"), "☰  " + L("Сценарий") };
        for (int i = 0; i < 4; i++) { var sc = (Screen)i; tabBtns[i] = Btn(names[i], () => { m.Screen = sc; RefreshAll(); }, size: 13, pad: new Thickness(14, 6, 14, 6)); tabBtns[i].Margin = new Thickness(0, 0, 6, 0); }
        liveBadge = Btn("● LIVE", () => m.Video.ToggleOutput(), Theme.Live, Brushes.White, 11, L("Открыть вывод"));
        padsBtn = Btn("⚡ " + L("Тычки"), () => { m.Settings.ShowPads = !m.Settings.ShowPads; m.Touch(); }, size: 12, tip: L("Показать или спрятать панель тычек внизу. Клавиши тычек работают и когда панель спрятана"));
        var addBtn = Btn("＋ " + L("Добавить"), AddFiles, size: 12, tip: L("Добавить музыку, видео или презентации"));
        trialBadge.MouseLeftButtonDown += (_, _) => ActivationWindow.Show(false);
        var header = Cols(
            (Row(0, logo, tabBtns[0], tabBtns[1], tabBtns[2], tabBtns[3]), Star()),
            (Row(8, trialBadge, liveBadge, screenNote, addBtn, padsBtn,
                Btn("⌨", HotkeysWindow.Show, size: 13, tip: L("Горячие клавиши")),
                Btn("?", GuideWindow.Show, size: 13, tip: K("Инструкция (⌘?)")),
                Btn("⚙", () => SettingsWindow.Show(m), size: 13, tip: K("Настройки (⌘,)"))), Auto));
        header.Margin = new Thickness(12, 8, 12, 8);

        var statusBar = new Border { Background = Theme.Panel, BorderBrush = Theme.Border, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 4, 12, 4), Child = Row(6, T("ⓘ", 12, Theme.Muted), status) };
        content.Margin = new Thickness(12, 0, 12, 8);
        pads.Margin = new Thickness(12, 0, 12, 8);
        Content = Rows((header, Auto), (content, Star()), (pads, Auto), (statusBar, Auto));

        m.Changed += RefreshAll;
        m.PadsChanged += pads.Refresh;
        m.StatusChanged += s => status.Text = s;
        m.Video.Changed += () => { video.Refresh(); games.Refresh(); RefreshHeader(); };
        m.Slides.Changed += games.Refresh;
        LicenseStore.Shared.Changed += RefreshHeader;
        tick.Tick += (_, _) => Tick();
        tick.Start();
        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += OnKeyUp;
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && !e.Handled) m.Import(f, m.Screen == Screen.music ? m.SelectedPlaylist : null); };
        Closing += (_, _) => { App.Quitting = true; m.Shutdown(); };
        Closed += (_, _) => Application.Current.Shutdown();
        status.Text = K("Добавь музыку, видео и презентации — кнопка «Добавить» или перетащи файлы в окно");
        RefreshAll();
    }

    void AddFiles()
    {
        var d = new OpenFileDialog { Multiselect = true, Title = L("Добавить музыку, видео или презентации"), Filter = "taspaMIX|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.wma;*.ogg;*.aiff;*.mp4;*.mov;*.m4v;*.wmv;*.avi;*.mkv;*.jpg;*.png;*.pptx;*.ppsx;*.ppt;*.pdf;*.odp;*.aimppl4;*.m3u;*.m3u8;*.pls;*.cue|*.*|*.*" };
        if (d.ShowDialog() == true) m.Import(d.FileNames, m.Screen == Screen.music ? m.SelectedPlaylist : null);
    }

    void RefreshAll()
    {
        for (int i = 0; i < 4; i++)
        {
            tabBtns[i].Background = (int)m.Screen == i ? Theme.AccentDim : Brushes.Transparent;
            tabBtns[i].BorderBrush = (int)m.Screen == i ? Theme.Accent : Brushes.Transparent;
        }
        music.Visibility = m.Screen == Screen.music ? Visibility.Visible : Visibility.Collapsed;
        video.Visibility = m.Screen == Screen.video ? Visibility.Visible : Visibility.Collapsed;
        games.Visibility = m.Screen == Screen.games ? Visibility.Visible : Visibility.Collapsed;
        rundown.Visibility = m.Screen == Screen.rundown ? Visibility.Visible : Visibility.Collapsed;
        pads.Visibility = m.Settings.ShowPads ? Visibility.Visible : Visibility.Collapsed;
        padsBtn.Background = m.Settings.ShowPads ? Theme.AccentDim : Theme.Raised;
        music.Refresh(); video.Refresh(); games.Refresh(); rundown.Refresh(); pads.Refresh();
        RefreshHeader();
    }

    void RefreshHeader()
    {
        var lic = LicenseStore.Shared;
        if (lic.Info == null && !lic.IsDevBuild)
        {
            trialBadge.Visibility = Visibility.Visible;
            bool active = lic.IsTrialActive;
            trialBadge.Background = active ? Theme.Raised : Theme.Live;
            trialBadge.Child = T(active ? L("Пробный период · осталось {0} дн.", lic.TrialDaysLeft) : L("Пробный период закончился · ввести ключ"), 11, active ? Theme.Gold : Brushes.White, FontWeights.SemiBold);
            trialBadge.ToolTip = L("Ввести ключ активации");
        }
        else trialBadge.Visibility = Visibility.Collapsed;
        bool live = m.Video.ProgramItem != null || m.Slides.Active || m.Video.LogoOn;
        liveBadge.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
        screenNote.Text = m.Video.OutputOnSecondScreen ? L("Второй экран подключён") : L("Второй экран не найден");
    }

    void Tick()
    {
        m.Tick();
        if (m.Screen == Screen.music) music.Tick();
        else if (m.Screen == Screen.video) video.Tick();
        else if (m.Screen == Screen.rundown) rundown.Tick();
        if (m.Settings.ShowPads && (DateTime.Now - lastPads).TotalMilliseconds > 300) { pads.Refresh(); lastPads = DateTime.Now; }
    }
    DateTime lastPads;

    // MARK: Горячие клавиши

    static int PadIndex(Key k)
    {
        var map = new Dictionary<Key, int>
        {
            [Key.D1] = 0, [Key.D2] = 1, [Key.D3] = 2, [Key.D4] = 3, [Key.D5] = 4, [Key.D6] = 5, [Key.D7] = 6, [Key.D8] = 7, [Key.D9] = 8, [Key.D0] = 9,
            [Key.Q] = 10, [Key.W] = 11, [Key.E] = 12, [Key.R] = 13, [Key.T] = 14, [Key.Y] = 15, [Key.U] = 16, [Key.I] = 17, [Key.O] = 18, [Key.P] = 19,
            [Key.A] = 20, [Key.S] = 21, [Key.D] = 22, [Key.F] = 23, [Key.G] = 24, [Key.H] = 25, [Key.J] = 26, [Key.K] = 27, [Key.L] = 28, [Key.OemSemicolon] = 29,
        };
        return map.TryGetValue(k, out var i) ? i : -1;
    }

    readonly HashSet<Key> held = new();

    void OnKeyDown(object s, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl)
        {
            switch (key)
            {
                case Key.Left: m.PlayPrevious(); e.Handled = true; return;
                case Key.Right: m.PlayNext(); e.Handled = true; return;
                case Key.O: AddFiles(); e.Handled = true; return;
                case Key.OemComma: SettingsWindow.Show(m); e.Handled = true; return;
            }
            return;
        }
        if (e.IsRepeat && PadIndex(key) >= 0) { e.Handled = true; return; }
        switch (key)
        {
            case Key.Space: m.TogglePlay(); break;
            case Key.Enter: m.Video.Take(m.Settings.Transition); break;
            case Key.Escape: m.StopAll(); break;
            case Key.N: m.RundownNext(); break;
            case Key.C: m.ToggleCue(SelectedTrack()); break;
            case Key.B: m.Video.ToggleBlack(); break;
            case Key.M: m.Video.ToggleLogo(); break;
            case Key.Left: case Key.PageUp: m.SlidePrevious(); break;
            case Key.Right: case Key.PageDown: m.SlideNext(); break;
            case Key.Back: m.Slides.Back(); break;
            case Key.OemOpenBrackets: m.SwitchBank(-1); break;
            case Key.OemCloseBrackets: m.SwitchBank(1); break;
            case Key.F1: GuideWindow.Show(); break;
            default:
                int p = PadIndex(key);
                if (p < 0) return;
                held.Add(key);
                m.TriggerPad(p, true);
                break;
        }
        e.Handled = true;
    }

    void OnKeyUp(object s, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (held.Remove(key) && PadIndex(key) is int p && p >= 0) m.TriggerPad(p, false);
    }

    MediaItem SelectedTrack() => null;
}
