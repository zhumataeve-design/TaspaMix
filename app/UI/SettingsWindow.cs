using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static TaspaMix.Loc;
using static TaspaMix.Theme;

namespace TaspaMix;

/// Настройки: основное, звук, MIDI и Stream Deck
public static class SettingsWindow
{
    static Window open;
    static string assigning;

    public static void Show(AppModel m)
    {
        if (open != null) { open.Activate(); return; }
        var s = m.Settings;
        var tabs = new TabControl { Background = Theme.Panel, BorderBrush = Theme.Border };
        tabs.Items.Add(new TabItem { Header = L("Основное"), Content = Scroll(General(m, s)) });
        tabs.Items.Add(new TabItem { Header = L("Звук"), Content = Scroll(Sound(m, s)) });
        tabs.Items.Add(new TabItem { Header = L("MIDI и Stream Deck"), Content = Scroll(Midi(m, s)) });
        open = new Window { Title = L("Настройки (⌘,)").Replace(" (⌘,)", ""), Content = tabs, Width = 620, Height = 680, Background = Theme.Panel, Owner = Application.Current.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        open.Closed += (_, _) => { open = null; assigning = null; m.Touch(); };
        open.Show();
    }

    static ScrollViewer Scroll(UIElement e) => new() { Content = new Border { Padding = new Thickness(16), Child = e }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    static TextBlock Head(string t) { var x = T(t, 14, Theme.Gold, FontWeights.Bold); x.Margin = new Thickness(0, 10, 0, 2); return x; }
    static TextBlock Note(string t, Brush c = null) => T(t, 11, c ?? Theme.Muted, wrap: TextWrapping.Wrap);

    static ComboBox Combo<T>(IEnumerable<(T Value, string Title)> items, T current, Action<T> changed)
    {
        var cb = new ComboBox { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
        int i = 0, sel = 0;
        foreach (var (v, t) in items) { cb.Items.Add(new ComboBoxItem { Content = t, Tag = v }); if (Equals(v, current)) sel = i; i++; }
        cb.SelectedIndex = cb.Items.Count > 0 ? sel : -1;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem it) changed((T)it.Tag); };
        return cb;
    }

    static UIElement General(AppModel m, AppSettings s)
    {
        var col = new StackPanel();
        col.Children.Add(Head(L("Язык") + " / Тіл / Language"));
        col.Children.Add(Combo(new[] { AppLanguage.ru, AppLanguage.kk, AppLanguage.en }.Select(l => (l, Lang.Title(l))), Lang.Current, l => Lang.SwitchTo(l)));

        col.Children.Add(Head(L("Вывод на экран")));
        var displays = Displays.All();
        var items = new List<(string, string)> { (null, L("Автоматически (второй экран)")) };
        items.AddRange(displays.Select(d => (d.Id, $"{d.Name} — {d.Bounds.Width}×{d.Bounds.Height}" + (d.Primary ? " ★" : ""))));
        col.Children.Add(Row(8, T(L("Экран для вывода"), 12), Combo(items, s.OutputDisplay, v => { s.OutputDisplay = v; m.ScheduleSave(); m.Video.RecreateOutput(); })));
        if (!displays.Any(d => !d.Primary)) col.Children.Add(Note(L("Второй экран не подключён — вывод откроется в обычном окне для проверки.")));
        col.Children.Add(Row(8, T(L("Когда видео закончилось"), 12), Combo(new[] { (VideoEndBehavior.black, L("Чёрный экран")), (VideoEndBehavior.logo, L("Логотип taspaMIX")), (VideoEndBehavior.freeze, L("Оставить последний кадр")) }, s.VideoEnd, v => { s.VideoEnd = v; m.ScheduleSave(); })));
        col.Children.Add(Check(L("Плавно убирать музыку, когда видео выходит на экран"), s.FadeMusicOnVideo, v => { s.FadeMusicOnVideo = v; m.ScheduleSave(); }));
        var photoText = T(L("{0} с", s.PhotoInterval), 12, Theme.Muted);
        col.Children.Add(Row(8, T(L("Слайд-шоу из папки: фото на"), 12), Slider(2, 20, s.PhotoInterval, v => { s.PhotoInterval = Math.Round(v); photoText.Text = L("{0} с", s.PhotoInterval); m.ScheduleSave(); }, 160), photoText));
        col.Children.Add(Note(NdiLib.Shared.IsAvailable
            ? L("NDI найден ({0}): источники из сети добавляются через «Добавить вход → NDI». Картинка и звук идут в программу, звук — в выход «Зал».", System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(NdiLib.Shared.LoadedFrom)))
            : L("NDI не найден. Чтобы принимать NDI, установи бесплатные NDI Tools с ndi.video и перезапусти taspaMIX."), NdiLib.Shared.IsAvailable ? Theme.Green : Theme.Gold));
        if (!NdiLib.Shared.IsAvailable) col.Children.Add(Btn(L("Скачать NDI Tools (бесплатно)…"), () => VideoScreen.Open("https://ndi.video/tools/"), size: 11));

        col.Children.Add(Head(L("Презентации")));
        col.Children.Add(Row(8, T(L("Показывать через"), 12), Combo(new[] { (PresentationApp.builtin, L("Встроенный показ taspaMIX")), (PresentationApp.powerpoint, "Microsoft PowerPoint") }, s.PresentationApp == PresentationApp.builtin ? PresentationApp.builtin : PresentationApp.powerpoint, v => { s.PresentationApp = v; m.ScheduleSave(); })));
        var so = SlideShow.SofficePath;
        col.Children.Add(Note(so != null ? L("LibreOffice найден: PPTX, KEY и ODP показываются прямо в окне вывода. ({0})", so) : L("LibreOffice не найден. Без него встроенный показ открывает только PDF. Установи бесплатно с libreoffice.org."), so != null ? Theme.Green : Theme.Gold));
        if (so == null) col.Children.Add(Btn("libreoffice.org", () => VideoScreen.Open("https://www.libreoffice.org/download/download-libreoffice/"), size: 11));
        col.Children.Add(Note(PresentationController.PowerPointInstalled ? "Microsoft PowerPoint ✓" : L("PowerPoint — нет")));

        col.Children.Add(Head(L("Лицензия…").TrimEnd('…')));
        col.Children.Add(Row(8, Btn(L("Лицензия…"), ActivationWindow.ShowInfo), Btn(L("Что нового"), () => WhatsNew.ShowIfNeeded(true))));
        col.Children.Add(Note("taspaMIX " + typeof(App).Assembly.GetName().Version?.ToString(3) + " · Windows · " + MachineID.Code));
        return col;
    }

    static UIElement Sound(AppModel m, AppSettings s)
    {
        var col = new StackPanel();
        var devs = AudioDevices.Outputs();
        var list = new List<(string, string)> { (null, L("Системный выход")) };
        list.AddRange(devs.Select(d => (d.Id, d.Name)));
        var warn = Note("", Theme.Gold);
        void Warn() => warn.Text = m.Audio.CueSameAsHall ? L("Сейчас зал и наушники на одном выходе — CUE будет слышно в зале. Подключи USB-звуковую карту или наушники и выбери их для CUE.") : "";
        col.Children.Add(Head(L("Выходы")));
        col.Children.Add(T(L("Выход в зал (музыка, тычки, видео)"), 12));
        col.Children.Add(Combo(list, s.HallDeviceUID, v =>
        {
            s.HallDeviceUID = v; m.ScheduleSave();
            if (!m.Audio.SwitchHall(v)) m.SetStatus(L("Не удалось переключить выход — устройство недоступно"));
            m.ApplyAudioSettings(); Warn();
        }));
        col.Children.Add(Note(L("Звук видео на экране") + ": Windows → " + L("Системный выход")));
        col.Children.Add(T(L("Выход наушников (CUE, Preview)"), 12));
        col.Children.Add(Combo(list, s.CueDeviceUID, v => { s.CueDeviceUID = v; m.Audio.CueDeviceId = v; m.ScheduleSave(); Warn(); }));
        Warn(); col.Children.Add(warn);
        col.Children.Add(Btn(L("Обновить список устройств"), () => { open?.Close(); Show(m); }, size: 11));
        col.Children.Add(Check(L("Защита колонок (лимитер на общем выходе)"), s.LimiterEnabled, v => { s.LimiterEnabled = v; m.Audio.Limiter.Enabled = v; m.ScheduleSave(); }));

        col.Children.Add(Head(L("Музыка")));
        var xfText = T(s.Crossfade > 0 ? L("{0} с", s.Crossfade) : L("выкл"), 12, Theme.Muted);
        col.Children.Add(Row(8, T(L("Плавный переход между треками"), 12), Slider(0, 10, s.Crossfade, v => { s.Crossfade = Math.Round(v); xfText.Text = s.Crossfade > 0 ? L("{0} с", s.Crossfade) : L("выкл"); m.ScheduleSave(); }, 160), xfText));
        col.Children.Add(Check(L("Плавный переход и при запуске трека вручную"), s.CrossfadeOnManual, v => { s.CrossfadeOnManual = v; m.ScheduleSave(); }));
        col.Children.Add(Check(L("Автоматически играть следующий трек плейлиста"), s.AutoAdvance, v => { s.AutoAdvance = v; m.Touch(); }));

        col.Children.Add(Head(L("Тычки")));
        col.Children.Add(Check(L("Приглушать музыку, пока играет тычка"), s.DuckEnabled, v => { s.DuckEnabled = v; m.Audio.SetDuck(v, s.DuckLevel); m.Touch(); }));
        var duckText = T($"{s.DuckLevel * 100:0}%", 12, Theme.Muted);
        col.Children.Add(Row(8, T(L("Музыка под тычкой"), 12), Slider(0.05, 0.8, s.DuckLevel, v => { s.DuckLevel = Math.Round(v, 2); duckText.Text = $"{s.DuckLevel * 100:0}%"; m.Audio.SetDuck(s.DuckEnabled, s.DuckLevel); m.ScheduleSave(); }, 160), duckText));
        var fadeText = T(s.PadFadeOut > 0 ? L("{0} с", s.PadFadeOut) : L("сразу"), 12, Theme.Muted);
        col.Children.Add(Row(8, T(L("Плавная остановка тычки"), 12), Slider(0, 2, s.PadFadeOut, v => { s.PadFadeOut = Math.Round(v, 1); fadeText.Text = s.PadFadeOut > 0 ? L("{0} с", s.PadFadeOut) : L("сразу"); m.Audio.PadFadeOut = s.PadFadeOut; m.ScheduleSave(); }, 160), fadeText));
        return col;
    }

    static UIElement Midi(AppModel m, AppSettings s)
    {
        var col = new StackPanel();
        var midi = MidiInput.Shared;
        midi.Start();
        col.Children.Add(Head(L("MIDI-контроллер")));
        col.Children.Add(Note(midi.Sources.Count == 0 ? L("Контроллер не найден. Подключи по USB — он появится сам.") : L("Подключено: {0}", string.Join(", ", midi.Sources))));
        var last = Note(L("Последнее нажатие: {0}", midi.LastMessage));
        col.Children.Add(last);
        col.Children.Add(Note(L("Нажми «Назначить», потом кнопку или пэд на контроллере.")));
        var rows = new StackPanel();
        void Build()
        {
            rows.Children.Clear();
            foreach (var (id, title) in AppModel.RemoteCommands)
            {
                var cid = id;
                var label = s.Midi.TryGetValue(id, out var b) ? b.Label : "—";
                var btn = Btn(assigning == id ? L("Жду нажатия…") : L("Назначить"), () => { assigning = assigning == cid ? null : cid; Build(); }, assigning == id ? Theme.Gold : Theme.Raised, size: 11, pad: new Thickness(6, 2, 6, 2));
                var clear = s.Midi.ContainsKey(id) ? Btn("✕", () => { s.Midi.Remove(cid); m.ScheduleSave(); Build(); }, size: 10, pad: new Thickness(5, 1, 5, 1)) : null;
                var r = Cols((T(title, 12), Star()), (T(label, 11, Theme.Muted), Px(110)), (btn, Auto), (clear ?? (UIElement)new Border { Width = 22 }, Px(26)));
                r.Margin = new Thickness(0, 2, 0, 2);
                rows.Children.Add(r);
            }
        }
        midi.Message += b =>
        {
            last.Text = L("Последнее нажатие: {0}", b.Label);
            if (assigning != null && open != null)
            {
                foreach (var k in s.Midi.Where(kv => kv.Value.Status == b.Status && kv.Value.Channel == b.Channel && kv.Value.Number == b.Number).Select(kv => kv.Key).ToList()) s.Midi.Remove(k);
                s.Midi[assigning] = b; assigning = null; m.ScheduleSave(); Build();
            }
        };
        Build();
        col.Children.Add(rows);
        col.Children.Add(Head(L("Stream Deck и ярлыки")));
        col.Children.Add(Note(L("В Stream Deck добавь действие «Открыть» (Website / Open) с адресом — кнопка будет управлять taspaMIX:")));
        foreach (var (url, title) in new[] { ("taspamix://play", L("Play / пауза")), ("taspamix://next", L("Сценарий: далее")), ("taspamix://take", L("На экран")), ("taspamix://stop", L("Стоп всё")), ("taspamix://pad/1", L("Тычка 1 (…30)")), ("taspamix://black", L("Чёрный экран")), ("taspamix://slide/next", L("Слайд вперёд")), ("taspamix://wheel", L("Крутить колесо")) })
            col.Children.Add(Cols((new TextBox { Text = url, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Theme.Accent }, Px(200)), (T(title, 12), Star())));
        return col;
    }
}
