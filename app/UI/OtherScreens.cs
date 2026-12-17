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

/// «Игры»: список презентаций, большой кликабельный слайд, навигация, таймер/колесо/титры
public sealed class GamesScreen : Grid
{
    readonly AppModel m;
    readonly ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly TextBlock head = T("", 12, Theme.Muted), status = T("", 11, Theme.Muted, wrap: TextWrapping.Wrap), counter = T("", 12, Theme.Muted);
    readonly Image curThumb = new() { Height = 70, Stretch = Stretch.Uniform }, nextThumb = new() { Height = 70, Stretch = Stretch.Uniform };
    public readonly ToolsPanel Tools;
    string key = "";

    public GamesScreen(AppModel m)
    {
        this.m = m;
        Tools = new ToolsPanel(m);
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is ListBoxItem li && li.Tag is string p) m.StartPresentation(m.Item(p)); };
        list.AllowDrop = true;
        list.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) m.Import(f); e.Handled = true; };
        list.ContextMenuOpening += (_, _) =>
        {
            var cm = new ContextMenu();
            if (list.SelectedItem is ListBoxItem li && li.Tag is string p && m.Item(p) is MediaItem it)
            {
                cm.Items.Add(Item(L("Показать"), () => m.StartPresentation(it)));
                cm.Items.Add(Item(L("Добавить в сценарий"), () => m.AddToRundown(it)));
                cm.Items.Add(Item(L("Убрать из списка"), () => m.RemoveFromLibrary(new[] { p })));
            }
            list.ContextMenu = cm;
        };
        var add = Btn(L("Добавить"), () =>
        {
            var d = new OpenFileDialog { Multiselect = true, Filter = "PowerPoint/PDF|*.pptx;*.ppsx;*.ppt;*.pdf;*.odp;*.key|*.*|*.*" };
            if (d.ShowDialog() == true) m.Import(d.FileNames);
        }, size: 11);
        var thumbs = Row(6, Col(2, Caps(L("СЕЙЧАС"), Theme.Live), curThumb), Col(2, Caps(L("ДАЛЕЕ")), nextThumb));
        var nav = Row(4, Btn("▶", () => { if (list.SelectedItem is ListBoxItem li && li.Tag is string p) m.StartPresentation(m.Item(p)); }, size: 11, tip: L("Показать выбранную презентацию")),
            Btn("◀", m.SlidePrevious, size: 11, tip: L("Предыдущий слайд (←)")), Btn("▶▶", m.SlideNext, size: 11, tip: L("Следующий слайд (→)")),
            Btn("■", () => m.Slides.Stop(), size: 11, tip: L("Завершить показ")), counter);
        var left = Card(Rows((Cols((Caps(L("ИГРЫ И ПРЕЗЕНТАЦИИ"), Theme.Gold), Star()), (add, Auto)), Auto), (thumbs, Auto), (list, Star()), (Col(4, status, nav), Auto)));
        thumbs.Margin = new Thickness(0, 6, 0, 6);

        var monitor = ProgramMonitor.Create(m.Video, true);
        ((Border)monitor).BorderBrush = Theme.Live; ((Border)monitor).BorderThickness = new Thickness(2);
        var navBar = Row(6,
            Btn("◀◀", m.SlidePrevious, tip: L("Предыдущий слайд (←)")),
            Btn("▶▶  " + L("Дальше"), m.SlideNext, Accent, Brushes.White, tip: L("Следующий слайд (→)")),
            Btn("↩", () => m.Slides.Back(), tip: L("Вернуться по переходам, например из вопроса в меню игры (Backspace)")),
            Btn("⏮ " + L("Сначала"), () => m.Slides.First(), tip: L("В начало")),
            Btn("■ " + L("Завершить"), () => m.Slides.Stop()));
        var center = Card(Rows((Row(6, Caps("● " + L("НА ЭКРАНЕ"), Theme.Live), head), Auto), (monitor, Star()), (navBar, Auto)));
        Children.Add(Cols((left, Px(250)), (new Border { Width = 8 }, Auto), (center, Star()), (new Border { Width = 8 }, Auto), (Tools, Px(280))));
    }

    public void Refresh()
    {
        var items = m.Presentations.ToList();
        var k = string.Join("|", items.Select(i => i.Path)) + m.SelectedPresentation;
        if (k != key)
        {
            key = k;
            list.Items.Clear();
            foreach (var it in items)
            {
                var li = new ListBoxItem { Tag = it.Path, Content = Row(6, T(Formats.Ext(it.Path) == "pdf" ? "📄" : "🎲", 12), T(it.Name, 12)), Foreground = Theme.Text, Padding = new Thickness(4) };
                list.Items.Add(li);
                if (it.Path == m.SelectedPresentation) list.SelectedItem = li;
            }
            if (items.Count == 0) list.Items.Add(new ListBoxItem { IsEnabled = false, Content = T(L("Перетащи сюда PPTX, KEY или PDF.\nДвойной клик — показать на экране."), 12, Theme.Muted, wrap: TextWrapping.Wrap) });
        }
        var s = m.Slides;
        head.Text = s.Active ? L("{0} · кнопки игры нажимаются прямо на картинке", s.Name) : L("выбери игру слева: двойной клик");
        status.Text = s.Active ? s.Status : (s.Preparing ? s.Status : L("Показ слайдов не запущен"));
        counter.Text = s.Active ? $"{s.Index + 1}/{s.Count}" : "";
        curThumb.Source = s.CurrentThumb; nextThumb.Source = s.NextThumb;
        Tools.Refresh();
    }
}

/// «Сценарий» вечера
public sealed class RundownScreen : Grid
{
    readonly AppModel m;
    readonly StackPanel steps = new();
    readonly DeckPanel deck;
    readonly Button nextBtn;
    readonly TextBlock now = T("", 13, Theme.Gold, FontWeights.Bold);
    string key = "";

    public RundownScreen(AppModel m)
    {
        this.m = m;
        deck = new DeckPanel(m, 44);
        nextBtn = Btn(L("СТАРТ  (N)"), m.RundownNext, Live, Brushes.White, 14, pad: new Thickness(18, 8, 18, 8), bold: true);
        var noteBtn = Btn(L("Заметка"), () => EditStep(null), tip: L("Шаг без файла: тост, выход гостей, напоминание"));
        var restart = Btn(L("Сначала"), () => { m.RundownIndex = -1; m.Touch(); });
        var scroll = new ScrollViewer { Content = steps, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AllowDrop = true };
        scroll.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] f)
            {
                m.Import(f, quiet: true);
                foreach (var p in f) if (m.Item(p) is MediaItem it) m.AddToRundown(it);
            }
            else if (e.Data.GetDataPresent("taspa-paths"))
                foreach (var p in ((string)e.Data.GetData("taspa-paths")).Split('\n')) if (m.Item(p) is MediaItem it) m.AddToRundown(it);
            e.Handled = true;
        };
        var left = Card(Rows((Cols((Row(8, Caps(L("Сценарий вечера").ToUpper(), Theme.Gold), now), Star()), (Row(6, noteBtn, restart, nextBtn), Auto)), Auto), (new Border { Height = 8 }, Auto), (scroll, Star())));
        var monitor = ProgramMonitor.Create(m.Video, true); monitor.Height = 200;
        var right = Rows((deck, Auto), (new Border { Height = 8 }, Auto), (Col(4, Caps(L("НА ЭКРАНЕ"), Theme.Live), monitor), Auto));
        Children.Add(Cols((left, Star()), (new Border { Width = 8 }, Auto), (right, Px(460))));
    }

    void EditStep(RundownStep s)
    {
        var title = new TextBox { Text = s?.Title ?? "" }; var time = new TextBox { Text = s?.Time ?? "", Width = 90 }; var note = new TextBox { Text = s?.Note ?? "", AcceptsReturn = true, Height = 60, TextWrapping = TextWrapping.Wrap };
        Window w = null;
        var save = Btn(L("Сохранить"), () =>
        {
            if (string.IsNullOrWhiteSpace(title.Text)) return;
            if (s == null) m.State.Rundown.Add(new RundownStep { Title = title.Text.Trim(), Kind = RundownKind.note, Time = time.Text.Trim(), Note = note.Text.Trim() });
            else { s.Title = title.Text.Trim(); s.Time = time.Text.Trim(); s.Note = note.Text.Trim(); }
            m.Touch(); w.Close();
        }, Accent, Brushes.White);
        var row = Row(8, Btn(L("Отмена"), () => w.Close()), save); row.HorizontalAlignment = HorizontalAlignment.Right;
        w = Dialog(s == null ? L("Шаг-заметка") : L("Шаг сценария"), new StackPanel
        {
            Margin = new Thickness(16),
            Children = { T(L("Название (например: Выход молодых)"), 11, Theme.Muted), title, new Border { Height = 6 }, T(L("Время (19:30)"), 11, Theme.Muted), time, new Border { Height = 6 }, T(L("Заметка для себя"), 11, Theme.Muted), note, new Border { Height = 12 }, row }
        });
        w.ShowDialog();
    }

    public void Refresh()
    {
        var k = string.Join("|", m.State.Rundown.Select(s => s.Id + s.Title + s.Time + s.Note)) + m.RundownIndex;
        nextBtn.Content = T(m.RundownIndex < 0 ? L("СТАРТ  (N)") : L("ДАЛЕЕ  (N)"), 14, Brushes.White, FontWeights.Bold);
        now.Text = m.RundownIndex >= 0 && m.RundownIndex < m.State.Rundown.Count ? L("Сейчас: {0}", m.State.Rundown[m.RundownIndex].Title) : "";
        deck.Refresh();
        if (k == key) return;
        key = k;
        steps.Children.Clear();
        if (m.State.Rundown.Count == 0)
            steps.Children.Add(T(K("Собери программу вечера:\nперетащи сюда треки, видео и презентации из списков\nили правый клик по файлу → «Добавить в сценарий».\nНа мероприятии жми N — запустится следующий шаг."), 13, Theme.Muted, wrap: TextWrapping.Wrap));
        for (int i = 0; i < m.State.Rundown.Count; i++)
        {
            var s = m.State.Rundown[i]; int idx = i;
            bool cur = i == m.RundownIndex, done = i < m.RundownIndex;
            string icon = s.Kind switch { RundownKind.track => "♫", RundownKind.video => "🎬", RundownKind.presentation => "🎲", _ => "💬" };
            if (s.Path != null && Formats.Image.Contains(Formats.Ext(s.Path))) icon = "🖼";
            bool missing = s.Path != null && !(m.Item(s.Path)?.Exists ?? File.Exists(s.Path));
            var info = Col(1, T(s.Title, 14, done ? Theme.Muted : Theme.Text, FontWeights.SemiBold), s.Note.Length > 0 ? T(s.Note, 11, Theme.Muted, wrap: TextWrapping.Wrap) : null, missing ? T(L("Файл не найден"), 11, Theme.Live) : null);
            var row = Cols((T($"{i + 1}", 12, Theme.Muted), Px(28)), (T(s.Time, 12, Theme.Gold), Px(52)), (T(icon, 16), Px(30)), (info, Star()),
                (Btn(L("Запустить"), () => m.RunStep(idx), size: 11, tip: L("Запустить этот шаг")), Auto));
            var card = new Border { Child = row, Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 4), CornerRadius = new CornerRadius(6), Background = cur ? Theme.Selected : Theme.Raised, BorderBrush = cur ? Theme.Gold : Theme.Border, BorderThickness = new Thickness(cur ? 2 : 1) };
            var cm = new ContextMenu();
            cm.Items.Add(Item(L("Запустить"), () => m.RunStep(idx)));
            cm.Items.Add(Item(L("Изменить…"), () => EditStep(s)));
            cm.Items.Add(Item(L("Поднять выше"), () => { if (idx > 0) { m.State.Rundown.RemoveAt(idx); m.State.Rundown.Insert(idx - 1, s); m.Touch(); } }, idx > 0));
            cm.Items.Add(Item(L("Опустить ниже"), () => { if (idx < m.State.Rundown.Count - 1) { m.State.Rundown.RemoveAt(idx); m.State.Rundown.Insert(idx + 1, s); m.Touch(); } }, idx < m.State.Rundown.Count - 1));
            cm.Items.Add(Item(L("Удалить шаг"), () => { m.State.Rundown.RemoveAt(idx); if (m.RundownIndex >= idx) m.RundownIndex--; m.Touch(); }));
            card.ContextMenu = cm;
            card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) m.RunStep(idx); };
            steps.Children.Add(card);
        }
    }

    public void Tick() => deck.Tick();
}

/// Тычки: 30 кнопок, 4 банка
public sealed class PadsPanel : Border
{
    readonly AppModel m;
    readonly UniformGrid grid = new() { Columns = 10, Rows = 3 };
    readonly StackPanel banks = new() { Orientation = Orientation.Horizontal };
    public static readonly string[] Keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";" };
    readonly Border[] cells = new Border[30];

    public PadsPanel(AppModel m)
    {
        this.m = m;
        for (int i = 0; i < 30; i++) { cells[i] = Cell(i); grid.Children.Add(cells[i]); }
        var duck = Check(L("Приглушать музыку"), m.Settings.DuckEnabled, v => { m.Settings.DuckEnabled = v; m.Audio.SetDuck(v, m.Settings.DuckLevel); m.ScheduleSave(); });
        duck.ToolTip = L("Пока играет тычка, музыка становится тише и потом плавно возвращается");
        var vol = Slider(0, 1.2, m.Settings.PadVolume, v => { m.Settings.PadVolume = v; m.Audio.SetPadVolume(v); m.ScheduleSave(); }, 90);
        var head = Cols((Row(8, Caps("⚡ " + L("ТЫЧКИ"), Theme.Gold), banks), Star()), (Row(8, duck, T("🔊", 12), vol, Btn(L("Стоп все"), () => { m.Audio.StopAllPads(); }, size: 11)), Auto));
        Child = Rows((head, Auto), (grid, Star()));
        grid.Margin = new Thickness(0, 6, 0, 0);
        Background = Theme.Panel; BorderBrush = Theme.Border; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(8); Padding = new Thickness(8);
        Height = 190;
    }

    Border Cell(int i)
    {
        var b = new Border { Margin = new Thickness(2), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, AllowDrop = true, Padding = new Thickness(5, 3, 5, 3) };
        b.MouseLeftButtonDown += (_, _) => { if (m.Pad(i) == null) Assign(i); else m.TriggerPad(i, true); };
        b.MouseLeftButtonUp += (_, _) => m.TriggerPad(i, false);
        b.Drop += (_, e) =>
        {
            var path = e.Data.GetDataPresent("taspa-paths") ? ((string)e.Data.GetData("taspa-paths")).Split('\n')[0] : (e.Data.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault();
            if (path != null) m.AssignPad(i, path);
            e.Handled = true;
        };
        b.ContextMenuOpening += (_, _) => b.ContextMenu = Menu(i);
        b.ContextMenu = new ContextMenu();
        return b;
    }

    void Assign(int i)
    {
        var d = new OpenFileDialog { Title = L("Звук для слота {0}", i + 1), Filter = "Audio|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.wma;*.ogg;*.aiff|*.*|*.*" };
        if (d.ShowDialog() == true) m.AssignPad(i, d.FileName);
    }

    ContextMenu Menu(int i)
    {
        var cm = new ContextMenu();
        var p = m.Pad(i);
        cm.Items.Add(Item(L("Назначить звук…"), () => Assign(i)));
        if (p != null)
        {
            var mode = new MenuItem { Header = L("Режим") };
            foreach (PadMode md in Enum.GetValues(typeof(PadMode))) { var x = md; mode.Items.Add(Item(PadConfig.ModeTitle(md), () => m.UpdatePad(i, c => c.Mode = x), true, p.Mode == md)); }
            cm.Items.Add(mode);
            var vol = new MenuItem { Header = L("Громкость") };
            foreach (var v in new[] { 0.25f, 0.5f, 0.75f, 1f, 1.25f, 1.5f }) { var x = v; vol.Items.Add(Item($"{(int)(v * 100)}%", () => m.UpdatePad(i, c => c.Volume = x), true, Math.Abs(p.Volume - v) < 0.01)); }
            cm.Items.Add(vol);
            var color = new MenuItem { Header = L("Цвет") };
            for (int c = 0; c < Theme.PadColors.Length; c++) { int x = c; color.Items.Add(Item(L(Theme.PadColorNames[c]), () => m.UpdatePad(i, cfg => cfg.Color = x), true, p.Color == c)); }
            cm.Items.Add(color);
            cm.Items.Add(Item(L("Название тычки") + "…", () => { var n = Ask(L("Название тычки"), p.Name); if (n != null) m.UpdatePad(i, c => c.Title = string.IsNullOrWhiteSpace(n) ? null : n.Trim()); }));
            cm.Items.Add(new Separator());
            cm.Items.Add(Item(L("Очистить слот"), () => m.ClearPad(i)));
        }
        return cm;
    }

    public void Refresh()
    {
        banks.Children.Clear();
        for (int b = 0; b < 4; b++)
        {
            int k = b;
            var btn = Btn(m.BankName(b), () => m.SelectBank(k), b == m.Settings.CurrentBank ? Theme.AccentDim : Theme.Raised, size: 11, pad: new Thickness(8, 2, 8, 2), tip: L("Банк тычек (клавиши [ и ]). Правый клик — переименовать"));
            btn.Margin = new Thickness(0, 0, 4, 0);
            btn.ContextMenu = new ContextMenu { Items = { Item(L("Переименовать банк…"), () => { var n = Ask(L("Название банка"), m.BankName(k)); if (!string.IsNullOrWhiteSpace(n)) { m.Settings.PadBankNames[k] = n.Trim(); m.Touch(); } }) } };
            banks.Children.Add(btn);
        }
        var playing = m.Audio.PlayingPads();
        for (int i = 0; i < 30; i++)
        {
            var p = m.Pad(i);
            bool on = playing.Contains(m.Settings.CurrentBank * 30 + i);
            var cell = cells[i];
            cell.Background = on ? Theme.Gold : p == null ? Theme.Field : Theme.PadColors[Math.Clamp(p.Color, 0, Theme.PadColors.Length - 1)];
            cell.BorderBrush = on ? Brushes.White : Theme.Border;
            var fg = on ? Brushes.Black : Theme.Text;
            cell.Child = new StackPanel { Children = { T(Keys[i] + (p != null && p.Mode != PadMode.once ? (p.Mode == PadMode.loop ? "  ⟳" : "  ✋") : ""), 10, on ? Brushes.Black : Theme.Muted, FontWeights.Bold), T(p?.Name ?? "+", 11, fg, FontWeights.SemiBold) } };
            cell.ToolTip = p == null ? K("Кликни, чтобы назначить звук, или перетащи сюда трек из списка / файл из Finder") : L("{0}\n{1}. Клик — играть/стоп. Правый клик — настройки.", p.Name, PadConfig.ModeTitle(p.Mode));
        }
    }
}
