using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static TaspaMix.Loc;
using static TaspaMix.Theme;

namespace TaspaMix;

public class WhatsNewNote
{
    public int Id { get; set; }
    public string Version { get; set; }
    public string Date { get; set; }
    public List<string> Ru { get; set; }
    public List<string> Kk { get; set; }
    public List<string> En { get; set; }
    public List<string> Lines => Lang.Current switch { AppLanguage.kk => Kk, AppLanguage.en => En, _ => Ru } ?? (Lang.Current == AppLanguage.ru ? Ru : null);
}

public static class WhatsNew
{
    public static List<WhatsNewNote> Notes()
    {
        try
        {
            var p = Path.Combine(AppContext.BaseDirectory, "Resources", "whatsnew.json");
            return (JsonSerializer.Deserialize<List<WhatsNewNote>>(File.ReadAllText(p), Store.Json) ?? new()).Where(n => n.Lines != null).ToList();
        }
        catch { return new(); }
    }

    /// Показать новое с прошлого запуска
    public static void ShowIfNeeded(bool force = false)
    {
        var notes = Notes();
        if (notes.Count == 0) return;
        int seen = int.TryParse(Store.ReadSetting("whatsNewSeen"), out var s) ? s : 0;
        var fresh = force ? notes : notes.Where(n => n.Id > seen).ToList();
        Store.WriteSetting("whatsNewSeen", notes.Max(n => n.Id).ToString());
        if (fresh.Count == 0 || (!force && seen == 0 && Store.ReadSetting("firstRunDone") == null)) { Store.WriteSetting("firstRunDone", "1"); if (!force) return; }
        var col = new StackPanel();
        foreach (var n in fresh)
        {
            col.Children.Add(Row(8, T(L("Версия {0}", n.Version), 15, weight: FontWeights.Bold), T(n.Date, 11, Theme.Muted)));
            foreach (var l in n.Lines) col.Children.Add(T("•  " + K(l), 12, wrap: TextWrapping.Wrap));
            col.Children.Add(new Border { Height = 12 });
        }
        Window w = null;
        var ok = Btn(L("Понятно"), () => w.Close(), Accent, Brushes.White); ok.HorizontalAlignment = HorizontalAlignment.Right;
        w = Dialog("taspaMIX", new StackPanel { Margin = new Thickness(18), Children = { T("✨ " + L("ЧТО НОВОГО В taspaMIX"), 13, Theme.Gold, FontWeights.Bold), new Border { Height = 10 }, new ScrollViewer { Content = col, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok } }, 560);
        w.ShowDialog();
    }
}

/// Пробный период и ввод ключа
public static class ActivationWindow
{
    /// true — программа открыта (ключ или пробный период)
    public static bool Show(bool expired)
    {
        var lic = LicenseStore.Shared;
        var code = MachineID.Code;
        var keyBox = new TextBox { Height = 70, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
        var msg = T("", 12, Theme.Live, wrap: TextWrapping.Wrap);
        Window w = null;
        bool unlocked = false;
        var copyBtn = Btn(L("Скопировать"), null, size: 11);
        copyBtn.Click += (_, _) => { try { Clipboard.SetText(code); copyBtn.Content = T(L("Скопировано"), 11); } catch { } };
        var activate = Btn(L("Активировать"), () =>
        {
            switch (lic.Activate(keyBox.Text))
            {
                case LicenseStatus.Ok: unlocked = true; w.Close(); break;
                case LicenseStatus.OtherMachine: msg.Text = L("Этот ключ сделан для другого компьютера. Отправьте продавцу код этого компьютера, чтобы получить ключ."); break;
                default: msg.Text = L("Ключ не подошёл. Проверьте, что скопирован весь ключ, и попробуйте ещё раз."); break;
            }
        }, Accent, Brushes.White);
        var paste = Btn(L("Вставить из буфера"), () => { try { keyBox.Text = Clipboard.GetText(); } catch { } }, size: 11);
        var col = new StackPanel { Margin = new Thickness(22) };
        col.Children.Add(new Image { Source = VideoController.LoadLogo(), Height = 70, HorizontalAlignment = HorizontalAlignment.Left });
        col.Children.Add(T(expired ? L("Пробный период закончился") : L("Активация программы"), 20, weight: FontWeights.Bold));
        if (expired) col.Children.Add(T(L("Чтобы продолжить, введите ключ. Музыка, плейлисты, тычки и сценарии сохранены."), 12, Theme.Muted, wrap: TextWrapping.Wrap));
        else if (lic.TrialStart == null)
        {
            col.Children.Add(new Border { Height = 10 });
            col.Children.Add(Card(Col(6, T(L("Попробуйте {0} дней бесплатно", LicenseStore.TrialDays), 15, Theme.Gold, FontWeights.Bold),
                T(L("Все функции, без ключа и без оплаты. Ключ понадобится через неделю."), 12, Theme.Muted, wrap: TextWrapping.Wrap),
                Btn(L("Начать пробный период"), () => { lic.StartTrial(); unlocked = true; w.Close(); }, Gold, Brushes.Black, bold: true)), bg: Theme.Raised));
            col.Children.Add(new Border { Height = 10 });
            col.Children.Add(T(L("или, если уже купили:"), 12, Theme.Muted));
        }
        col.Children.Add(new Border { Height = 10 });
        col.Children.Add(T(L("1. Отправьте продавцу код этого компьютера:"), 12));
        col.Children.Add(Row(8, new Border { Background = Theme.Field, CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 5, 10, 5), Child = new TextBox { Text = code, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontFamily = new FontFamily("Consolas"), FontSize = 18, FontWeight = FontWeights.Bold } }, copyBtn));
        col.Children.Add(T(L("Ключ делается для одного компьютера и на другом не работает."), 11, Theme.Muted, wrap: TextWrapping.Wrap));
        col.Children.Add(new Border { Height = 10 });
        col.Children.Add(T(L("2. Вставьте ключ, который пришлёт продавец (начинается с TASPA1-):"), 12, wrap: TextWrapping.Wrap));
        col.Children.Add(keyBox);
        col.Children.Add(Row(8, paste, activate));
        col.Children.Add(msg);
        col.Children.Add(new Border { Height = 10 });
        var link = Btn(LicenseStore.ContactName, () => VideoScreen.Open(LicenseStore.ContactURL), Theme.Raised, Theme.Accent, size: 12);
        col.Children.Add(Row(8, T(L("Нет ключа? Напишите «ТАСПА» в директ Instagram:"), 12, Theme.Muted), link));
        w = new Window { Title = L("Лицензия taspaMIX"), Content = col, Width = 520, SizeToContent = SizeToContent.Height, Background = Theme.Panel, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize };
        try { w.Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Resources/AppIcon.ico")); } catch { }
        if (Application.Current.MainWindow != null && Application.Current.MainWindow.IsVisible) w.Owner = Application.Current.MainWindow;
        w.ShowDialog();
        return unlocked || lic.Unlocked;
    }

    public static void ShowInfo()
    {
        var lic = LicenseStore.Shared;
        string text;
        if (lic.Info != null) text = L("Зарегистрировано на: {0}\nКомпьютер: {1}", lic.Info.Name, lic.Info.Machine) + (lic.Info.Issued is DateTime d ? L("\nКлюч выдан: {0}", d.ToString("dd.MM.yyyy")) : "");
        else if (lic.IsDevBuild) text = L("Сборка для разработки: ключ не нужен.");
        else if (lic.IsTrialActive) text = L("Пробный период: осталось {0} дн. Ключ можно ввести в любой момент.\nКод этого компьютера: {1}", lic.TrialDaysLeft, MachineID.Code);
        else text = L("Пробный период закончился. При следующем запуске программа попросит ключ.\nКод этого компьютера: {0}", MachineID.Code);
        Window w = null;
        var row = Row(8, Btn(lic.Info != null ? L("Сменить ключ…") : L("Ввести ключ…"), () => { w.Close(); Show(false); }), Btn(L("Закрыть"), () => w.Close(), Accent, Brushes.White));
        row.HorizontalAlignment = HorizontalAlignment.Right;
        w = Dialog(L("Лицензия taspaMIX"), new StackPanel { Margin = new Thickness(18), Children = { T(L("Лицензия taspaMIX"), 15, weight: FontWeights.Bold), new Border { Height = 8 }, new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Theme.Text, FontSize = 13 }, new Border { Height = 12 }, row } }, 460);
        w.ShowDialog();
    }
}

/// Эквалайзер, выравнивание громкости, скорость и тональность
public static class EqWindow
{
    static Window open;
    public static void Show(AppModel m)
    {
        if (open != null) { open.Activate(); return; }
        var s = m.Settings;
        var sliders = new List<Slider>();
        var bands = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        string[] labels = { "31", "62", "125", "250", "500", L("1к"), L("2к"), L("4к"), L("8к"), L("16к") };
        void Apply() { m.Audio.SetEq(s.EqEnabled, s.EqGains, s.EqPreamp); m.ScheduleSave(); }
        for (int i = 0; i < 10; i++)
        {
            int k = i;
            var sl = new Slider { Orientation = Orientation.Vertical, Minimum = -12, Maximum = 12, Value = s.EqGains[i], Height = 150, Focusable = false, TickFrequency = 3, IsSnapToTickEnabled = false, HorizontalAlignment = HorizontalAlignment.Center };
            var val = T($"{s.EqGains[i]:+0;-0;0}", 10, Theme.Muted); val.HorizontalAlignment = HorizontalAlignment.Center;
            sl.ValueChanged += (_, e) => { s.EqGains[k] = Math.Round(e.NewValue, 1); val.Text = $"{s.EqGains[k]:+0;-0;0}"; Apply(); };
            sliders.Add(sl);
            var lbl = T(labels[i], 10, Theme.Muted); lbl.HorizontalAlignment = HorizontalAlignment.Center;
            bands.Children.Add(new StackPanel { Width = 42, Children = { val, sl, lbl } });
        }
        var presets = new WrapPanel();
        var defs = new (string, double[])[]
        {
            ("Ровно", new double[10]), ("Больше баса", new double[] { 6, 5, 3, 1, 0, 0, 0, 0, 0, 0 }), ("Меньше баса", new double[] { -6, -5, -3, -1, 0, 0, 0, 0, 0, 0 }),
            ("Голос чётче", new double[] { -2, -1, 0, 1, 3, 4, 3, 1, 0, 0 }), ("Ярче верх", new double[] { 0, 0, 0, 0, 0, 1, 2, 4, 5, 5 }),
            ("Танцпол", new double[] { 6, 5, 2, 0, -1, 0, 1, 2, 3, 3 }), ("Фон (мягко)", new double[] { 1, 1, 0, 0, -1, -2, -2, -3, -3, -4 }),
        };
        foreach (var (name, g) in defs)
        {
            var gg = g;
            var b = Btn(L(name), () => { for (int i = 0; i < 10; i++) sliders[i].Value = gg[i]; if (!s.EqEnabled) { s.EqEnabled = true; } Apply(); }, size: 11, pad: new Thickness(7, 3, 7, 3));
            b.Margin = new Thickness(0, 0, 4, 4); presets.Children.Add(b);
        }
        var pre = Slider(-12, 12, s.EqPreamp, v => { s.EqPreamp = Math.Round(v, 1); Apply(); }, 160);
        var tempoText = T("", 11, Theme.Muted); var pitchText = T("", 11, Theme.Muted);
        void UpdTP() { tempoText.Text = $"{s.Tempo * 100:0}%"; pitchText.Text = L("%+.0f полутон.").Replace("%+.0f", s.Pitch.ToString("+0;-0;0")); m.Audio.SetTempoPitch(s.Tempo, s.Pitch); }
        var tempo = Slider(0.75, 1.25, s.Tempo, v => { s.Tempo = Math.Round(v, 2); UpdTP(); }, 160);
        var pitch = Slider(-6, 6, s.Pitch, v => { s.Pitch = Math.Round(v); UpdTP(); }, 160);
        UpdTP();
        var col = new StackPanel { Margin = new Thickness(16) };
        col.Children.Add(Cols((Caps(L("ЭКВАЛАЙЗЕР"), Theme.Accent), Star()), (Check(L("Включён"), s.EqEnabled, v => { s.EqEnabled = v; Apply(); }), Auto)));
        col.Children.Add(Caps(L("Готовые настройки")));
        col.Children.Add(presets);
        col.Children.Add(bands);
        col.Children.Add(Row(8, T(L("Усил."), 11, Theme.Muted), pre));
        col.Children.Add(T(L("Эквалайзер действует только на музыку. Тычки и звук видео идут мимо него."), 11, Theme.Muted, wrap: TextWrapping.Wrap));
        col.Children.Add(new Border { Height = 10 });
        col.Children.Add(Check(L("Выравнивать громкость треков"), s.Normalize, v => { s.Normalize = v; m.ApplyAudioSettings(); m.ScheduleSave(); }));
        col.Children.Add(T(L("Тихие треки делает громче, громкие тише, чтобы не крутить ручку на каждой песне"), 11, Theme.Muted, wrap: TextWrapping.Wrap));
        col.Children.Add(new Border { Height = 10 });
        col.Children.Add(Row(8, T(L("Скорость"), 12), tempo, tempoText, Btn(L("сброс"), () => tempo.Value = 1, size: 10, pad: new Thickness(5, 1, 5, 1))));
        col.Children.Add(Row(8, T(L("Тональность"), 12), pitch, pitchText, Btn(L("сброс"), () => pitch.Value = 0, size: 10, pad: new Thickness(5, 1, 5, 1))));
        col.Children.Add(T(L("Скорость меняется без смены тональности, тональность без смены скорости. После перезапуска обе сбрасываются."), 11, Theme.Muted, wrap: TextWrapping.Wrap));
        open = new Window { Title = L("Эквалайзер"), Content = col, Width = 500, SizeToContent = SizeToContent.Height, Background = Theme.Panel, Owner = Application.Current.MainWindow, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        open.Closed += (_, _) => open = null;
        open.Show();
    }
}

/// Горячие клавиши
public static class HotkeysWindow
{
    public static void Show()
    {
        var rows = new (string, string)[]
        {
            (L("Пробел"), L("Play / пауза")), ("Ctrl+← / Ctrl+→", L("Предыдущий трек") + " / " + L("Следующий трек")), ("N", L("Сценарий: далее")), ("Enter", L("На экран")),
            ("Esc", L("Стоп всё")), ("C", L("Слушать в наушниках")), ("1…0, Q…P, A…;", L("Тычки")), ("[  ]", L("Банк тычек")),
            ("← →", L("Слайды")), ("Backspace", L("Слайд: назад по переходам")), ("B / M", L("Чёрный экран / логотип")), ("F1", L("Инструкция")), ("Ctrl+,", L("Настройки (⌘,)").Replace(" (⌘,)", "")),
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < rows.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var a = T(rows[i].Item1, 12, Theme.Gold, FontWeights.Bold); Grid.SetRow(a, i); g.Children.Add(a);
            var b = T(rows[i].Item2, 12); Grid.SetRow(b, i); Grid.SetColumn(b, 1); b.Margin = new Thickness(0, 3, 0, 3); g.Children.Add(b);
        }
        Window w = null;
        var ok = Btn(L("Закрыть"), () => w.Close(), Accent, Brushes.White); ok.HorizontalAlignment = HorizontalAlignment.Right;
        w = Dialog(L("Горячие клавиши"), new StackPanel { Margin = new Thickness(18), Children = { Caps(L("ГОРЯЧИЕ КЛАВИШИ"), Theme.Accent), new Border { Height = 8 }, g, new Border { Height = 10 }, ok } }, 460);
        w.ShowDialog();
    }
}

/// Инструкция
public static class GuideWindow
{
    static Window open;
    public static void Show()
    {
        if (open != null) { open.Activate(); return; }
        var sections = new (string, string[])[]
        {
            (L("С чего начать"), new[] { "Перетащи в окно музыку, видео, презентации или целые папки. Всё запоминается между запусками.", "Вверху четыре вкладки: Музыка, Видео, Игры, Сценарий. У каждой свой экран.", "Тычки внизу работают на всех вкладках. Кнопка «Тычки» в шапке прячет панель, клавиши при этом работают.", "Подключи второй экран или проектор: картинка уйдёт туда сама. Без второго экрана откроется тестовое окно." }),
            (L("Музыка (как AIMP)"), new[] { "Двойной клик по треку — играть. Пробел — пауза. ⌘← и ⌘→ — предыдущий и следующий трек.", "Плейлисты — вкладки над списком. «+» создаёт новый. Плейлист AIMP (.aimppl4), M3U или PLS просто перетащи в окно.", "«Добавить» под списком кладёт треки прямо в открытый плейлист, даже во время воспроизведения.", "Добавленная папка запоминается: новые файлы в ней сами появляются в «Всей музыке».", "Правый клик по треку: «Играть следующим», «В очередь», «Слушать в наушниках», «Добавить в сценарий».", "Кнопки под плеером: повтор, случайный порядок, «остановиться после этого трека», «Дальше» (автопереход с плавным переходом).", "VOCAL убирает голос и оставляет бас — для караоке и конкурсов.", "«Эквалайзер»: 10 полос и готовые настройки, выравнивание громкости треков, скорость и тональность.", "На волне трека можно отметить «Начало здесь» и «Конец здесь» или «✂ тишина» — тишина по краям обрежется." }),
            (L("Видео (как vMix)"), new[] { "Слева PREVIEW (готовишь), справа НА ЭКРАНЕ (то, что видит зал).", "Клик по плитке-входу — в Preview. Двойной клик — сразу на экран.", "CUT, FADE, DISSOLVE — вывести Preview на экран этим переходом. Enter — выбранным переходом.", "Входы: видео, фото, папка с фото (слайд-шоу), цвет (в том числе хромакей) и источники NDI из сети. Кнопка «Добавить вход».", "Папку с одними фото можно просто перетащить в окно — она станет слайд-шоу. Время на фото — в настройках.", "У видео-плитки кнопка ⟳ — крутить по кругу (заставка, фон).", "«ПОВЕРХ»: титр, таймер, колесо фортуны поверх картинки. «Чёрный» (B) и «Логотип» (M).", "Когда видео выходит на экран, музыка плавно затихает (можно выключить в настройках).", "NDI: нужны бесплатные NDI Tools с ndi.video. Принимаются картинка и звук; звук идёт в выход «Зал»." }),
            (L("Игры и презентации"), new[] { "Двойной клик по игре — показ на экране. PowerPoint не нужен: встроенный показ через LibreOffice.", "Кнопки игры (гиперссылки PowerPoint) нажимаются прямо на большой картинке слайда.", "← → — слайды. Backspace или ↩ — вернуться назад по переходам (из вопроса в меню игры).", "GIF, звук и видео внутри слайдов играют сами, как в PowerPoint.", "Справа таймер, колесо фортуны и титры для конкурсов." }),
            (L("Сценарий"), new[] { "Собери программу: перетащи треки, видео и игры или выбери «Добавить в сценарий» правым кликом.", "На мероприятии жми N — запустится следующий шаг. Добавляй заметки для себя между шагами." }),
            (L("Тычки"), new[] { "30 тычек на банк, 4 банка ([ и ] — переключить). Клавиши 1…0, Q…P, A…; работают в любой раскладке.", "Перетащи звук на тычку. Правый клик: режим (один раз, по кругу, пока держишь), цвет, громкость, название.", "Пока играет тычка, музыка приглушается («Приглушать музыку»). Esc — остановить всё." }),
            (L("Звук и наушники"), new[] { "В настройках выбери выход «Зал» и выход «Наушники» (нужна вторая звуковая карта или USB-наушники).", "CUE (или клавиша C) — послушать трек в наушниках, пока в зале играет другое.", "Лимитер не даёт звуку перегружаться. Красная надпись ПЕРЕГРУЗ — убавь громкость." }),
            (L("MIDI и Stream Deck"), new[] { "Настройки → MIDI: «Назначить» и нажми кнопку на контроллере.", "Stream Deck: действие «Открыть» с адресом вида taspamix://play — список адресов в настройках." }),
            (L("Пробный период и ключ"), new[] { "7 дней все функции бесплатно. Потом нужен ключ.", "Меню taspaMIX → «Лицензия…»: там код этого компьютера. Отправь его в Instagram @zhumataeve и вставь ключ, который придёт.", "Ключ работает только на одном компьютере, интернет не нужен." }),
        };
        var col = new StackPanel { Margin = new Thickness(20) };
        col.Children.Add(T(L("Инструкция taspaMIX"), 20, weight: FontWeights.Bold));
        foreach (var (title, lines) in sections)
        {
            col.Children.Add(new Border { Height = 12 });
            col.Children.Add(T(title, 15, Theme.Gold, FontWeights.Bold));
            foreach (var l in lines) col.Children.Add(T("•  " + K(l).Replace("Меню taspaMIX", "⚙ / taspaMIX"), 12, wrap: TextWrapping.Wrap));
        }
        open = new Window { Title = L("Инструкция"), Content = new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Width = 640, Height = 720, Background = Theme.Panel, Owner = Application.Current.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        open.Closed += (_, _) => open = null;
        open.Show();
    }
}
