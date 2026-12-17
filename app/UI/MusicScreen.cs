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

/// Плеер: сейчас играет, волна, транспорт, фейд, VOCAL, CUE, режимы
public sealed class DeckPanel : Border
{
    readonly AppModel m;
    readonly TextBlock title = T("", 20, weight: FontWeights.Bold), sub = T("", 12, Theme.Muted), time = T("00:00", 13, Theme.Muted), left = T("", 13, Theme.Muted);
    readonly WaveView wave = new() { Height = 64 };
    readonly LevelMeter meter = new() { Height = 6 };
    readonly TextBlock clip = T(L("ПЕРЕГРУЗ"), 11, Theme.Live, FontWeights.Bold);
    readonly Button playBtn, vocalBtn, cueBtn, repeatBtn, shuffleBtn, stopAfterBtn, autoBtn, queueBtn;

    public DeckPanel(AppModel m, double waveHeight = 64)
    {
        this.m = m;
        wave.Height = waveHeight;
        wave.Seek = t => m.Seek(t);
        clip.Visibility = Visibility.Collapsed;
        clip.ToolTip = L("Сигнал упирается в максимум — убавь громкость музыки или тычек");
        playBtn = Btn("▶", m.TogglePlay, Accent, Brushes.White, 16, L("Play (Пробел)"), new Thickness(16, 4, 16, 4));
        vocalBtn = Btn("VOCAL", m.ToggleVocal, tip: L("Убрать голос — минусовка из обычного трека"));
        cueBtn = Btn("🎧 CUE", () => m.ToggleCue(null), tip: L("Послушать выбранный трек в наушниках, пока в зале играет другой (C)"));
        repeatBtn = Btn("⟳", () => { m.Settings.RepeatMode = (RepeatMode)(((int)m.Settings.RepeatMode + 1) % 3); m.Touch(); });
        shuffleBtn = Btn("🔀", () => { m.Settings.Shuffle = !m.Settings.Shuffle; m.Touch(); }, tip: L("Случайный порядок"));
        stopAfterBtn = Btn("⏹︎│", () => { m.StopAfterCurrent = !m.StopAfterCurrent; m.Touch(); }, tip: L("Остановиться после этого трека"));
        autoBtn = Btn(L("Дальше"), () => { m.Settings.AutoAdvance = !m.Settings.AutoAdvance; m.Touch(); }, tip: L("Автоматически играть следующий трек (с плавным переходом)"));
        queueBtn = Btn(L("Очередь"), () => MusicScreen.ShowQueue(this), tip: L("Что сыграет дальше. Трек добавляется правым кликом: «Играть следующим» или «В очередь»"));
        var eqBtn = Btn(L("Эквалайзер"), () => EqWindow.Show(m), tip: L("Эквалайзер, выравнивание громкости, скорость и тональность"));
        var vol = Slider(0, 1.2, m.Settings.MusicVolume, v => { m.Settings.MusicVolume = v; m.Audio.SetMusicVolume(v); m.ScheduleSave(); }, 110);
        vol.ToolTip = L("Громкость");

        var transport = Row(6,
            Btn("⏮", m.PlayPrevious, tip: L("Предыдущий трек (или в начало этого)")), playBtn,
            Btn("⏭", () => m.PlayNext(), tip: L("Следующий трек")), Btn("⏹", m.StopMusic, tip: L("Стоп")),
            Btn(L("Фейд"), m.Fade, Theme.AccentDim, tip: L("Плавно убрать музыку за 2.5 секунды")), vocalBtn, cueBtn,
            T("🔊", 13), vol);
        var modes = Row(6, repeatBtn, shuffleBtn, stopAfterBtn, autoBtn, queueBtn, eqBtn);
        var head = Cols((Col(2, Caps(L("СЕЙЧАС ИГРАЕТ"), Theme.Accent), title, sub), Star()), (Col(4, Row(6, time, left), meter, clip), Px(150)));
        Child = Col(8, head, wave, Cols((transport, Star()), (modes, Auto)));
        Background = Theme.Panel; BorderBrush = Theme.Border; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(8); Padding = new Thickness(12);
        var ctx = new ContextMenu();
        ctx.Opened += (_, _) => BuildWaveMenu(ctx);
        wave.ContextMenu = ctx;
    }

    void BuildWaveMenu(ContextMenu ctx)
    {
        ctx.Items.Clear();
        var it = m.NowPlaying;
        if (it == null) return;
        double pos = m.Position;
        ctx.Items.Add(Item(L("[ Начало здесь") + "  " + Fmt.Time(pos), () => m.SetStart(it, pos)));
        ctx.Items.Add(Item(L("Конец здесь ]") + "  " + Fmt.Time(pos), () => m.SetEnd(it, pos)));
        ctx.Items.Add(Item(L("✂ Обрезать тишину в начале и конце"), () => m.TrimSilence(it)));
        ctx.Items.Add(Item(L("Сбросить обрезку"), () => m.ResetTrim(it), it.IsTrimmed));
    }

    public void Refresh()
    {
        var it = m.NowPlaying;
        title.Text = it?.Name ?? L("Ничего не воспроизводится");
        sub.Text = it == null ? "" : it.Folder + (it.IsTrimmed ? "  ✂" : "");
        playBtn.Content = T(m.IsPlaying ? "⏸" : "▶", 16, Brushes.White, FontWeights.Bold);
        playBtn.ToolTip = m.IsPlaying ? L("Пауза (Пробел)") : L("Play (Пробел)");
        vocalBtn.Background = m.Audio.Vocal ? Theme.Live : Theme.Raised;
        cueBtn.Background = m.Audio.CuePath != null ? Theme.Gold : Theme.Raised;
        var rm = m.Settings.RepeatMode;
        repeatBtn.Content = T(rm == RepeatMode.one ? "⟳1" : "⟳", 13);
        repeatBtn.Background = rm == RepeatMode.off ? Theme.Raised : Theme.AccentDim;
        repeatBtn.ToolTip = rm switch { RepeatMode.all => L("Повтор списка"), RepeatMode.one => L("Повтор трека"), _ => L("Без повтора") };
        shuffleBtn.Background = m.Settings.Shuffle ? Theme.AccentDim : Theme.Raised;
        stopAfterBtn.Background = m.StopAfterCurrent ? Theme.Gold : Theme.Raised;
        autoBtn.Background = m.Settings.AutoAdvance ? Theme.AccentDim : Theme.Raised;
        queueBtn.Content = T(m.Queue.Count > 0 ? L("Очередь: {0}", m.Queue.Count) : L("Очередь"), 12, weight: FontWeights.SemiBold);
    }

    public void Tick()
    {
        double pos = m.Position, dur = m.Duration;
        time.Text = Fmt.Time(pos) + " / " + Fmt.Time(dur);
        left.Text = dur > 0 ? L("осталось {0}", Fmt.Time(Math.Max(0, Math.Min(dur, m.NowPlaying?.EndAt ?? dur) - pos))) : "";
        wave.Update(m.NowPlaying?.Path, pos, dur, m.NowPlaying?.StartAt ?? 0, m.NowPlaying?.EndAt ?? 0);
        meter.Level = m.Audio.Limiter.Level; meter.InvalidateVisual();
        clip.Visibility = (DateTime.Now - m.Audio.Limiter.LastClip).TotalSeconds < 1.5 ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// «Музыка» как AIMP: плейлисты вкладками, список треков, очередь
public sealed class MusicScreen : Grid
{
    readonly AppModel m;
    public readonly DeckPanel Deck;
    readonly WrapPanel tabs = new();
    readonly ListView list;
    readonly TextBox search = new() { Width = 200 };
    readonly TextBlock total = T("", 12, Theme.Muted), empty = T("", 14, Theme.Muted, wrap: TextWrapping.Wrap);
    readonly StackPanel queuePanel = new();
    string lastKey = "";
    Point dragStart;

    public MusicScreen(AppModel m)
    {
        this.m = m;
        Deck = new DeckPanel(m);
        list = Lists.TrackList(out var grid);
        grid.Columns.Add(Lists.Col("", "Mark", 26));
        grid.Columns.Add(Lists.Col("№", "No", 44));
        grid.Columns.Add(Lists.Col(L("Название"), "Title", 420));
        grid.Columns.Add(Lists.Col(L("Папка"), "Folder", 170));
        grid.Columns.Add(Lists.Col(L("Длит."), "Dur", 70));
        list.MouseDoubleClick += (_, e) => { if (list.SelectedItem is TrackRow r) m.Play(m.Item(r.Path), m.SelectedPlaylist); };
        list.ContextMenuOpening += (_, _) => list.ContextMenu = BuildMenu();
        list.KeyDown += (_, e) => { if (e.Key == Key.Delete) RemoveSelected(); };
        list.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(null);
        list.PreviewMouseMove += OnDragMove;
        list.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent("taspa-paths") ? DragDropEffects.Move : e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        list.Drop += OnDrop;
        search.TextChanged += (_, _) => Refresh();
        search.ToolTip = L("Быстрый поиск");
        empty.TextAlignment = TextAlignment.Center; empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Center; empty.IsHitTestVisible = false;

        var addBtn = Btn(L("Добавить"), AddFiles, Accent, Brushes.White, tip: L("Добавить файлы или папку в этот список. Можно во время воспроизведения: трек появится сразу"));
        var removeBtn = Btn(L("Убрать"), RemoveSelected);
        var sortBtn = Btn(L("Сортировка") + " ▾", null);
        sortBtn.Click += (_, _) =>
        {
            var cm = new ContextMenu { PlacementTarget = sortBtn, Placement = PlacementMode.Top };
            foreach (var (k, t) in new[] { ("title", L("По названию")), ("folder", L("По папке")), ("duration", L("По длительности")), ("shuffle", L("Перемешать")) })
                cm.Items.Add(Item(t, () => m.SortList(m.SelectedPlaylist, k)));
            cm.IsOpen = true;
        };
        var bottom = Cols((Row(6, addBtn, removeBtn, sortBtn), Star()), (total, Auto));
        var listArea = new Grid { Children = { list, empty } };
        var left = Rows((Row(8, Caps(L("Плейлист").ToUpper()), new Border { Width = 10 }, T("🔍", 12), search), Auto), (tabs, Auto), (listArea, Star()), (bottom, Auto));
        tabs.Margin = new Thickness(0, 6, 0, 6); bottom.Margin = new Thickness(0, 6, 0, 0);

        var monitor = ProgramMonitor.Create(m.Video, false);
        monitor.Height = 160;
        var right = Rows(
            (Col(4, Caps(L("НА ЭКРАНЕ"), Theme.Live), monitor, Row(6, Btn(L("Чёрный"), () => m.Video.ToggleBlack(), size: 11), Btn(L("Логотип"), () => m.Video.ToggleLogo(), size: 11))), Auto),
            (new Border { Height = 10 }, Auto),
            (Card(Rows((Caps(L("ОЧЕРЕДЬ"), Theme.Accent), Auto), (new ScrollViewer { Content = queuePanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Star()))), Star()));

        var main = Cols((Rows((Deck, Auto), (new Border { Height = 10 }, Auto), (Card(left), Star())), Star()), (new Border { Width = 10 }, Auto), (right, Px(290)));
        Children.Add(main);
    }

    void AddFiles()
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = L("Добавить музыку"), Filter = "Audio|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.wma;*.ogg;*.aiff;*.aif;*.aimppl4;*.m3u;*.m3u8;*.pls;*.cue;*.xspf|*.*|*.*" };
        if (dlg.ShowDialog() == true) m.Import(dlg.FileNames, m.SelectedPlaylist);
    }

    List<string> Selected() => list.SelectedItems.Cast<TrackRow>().Select(r => r.Path).ToList();

    void RemoveSelected()
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        if (m.SelectedPlaylist != null) m.RemoveFromPlaylist(m.SelectedPlaylist, sel); else m.RemoveFromLibrary(sel);
    }

    ContextMenu BuildMenu()
    {
        var cm = new ContextMenu();
        var sel = Selected();
        var it = sel.Count > 0 ? m.Item(sel[0]) : null;
        if (it == null) { cm.Items.Add(Item(L("＋ Добавить файлы или папку"), AddFiles)); return cm; }
        cm.Items.Add(Item(L("▶ Воспроизвести"), () => m.Play(it, m.SelectedPlaylist)));
        cm.Items.Add(Item(L("Играть следующим"), () => m.PlayNextInQueue(it.Path)));
        cm.Items.Add(m.Queue.Contains(it.Path) ? Item(L("Убрать из очереди"), () => m.RemoveFromQueue(it.Path)) : Item(L("В очередь"), () => { foreach (var p in sel) m.AddToQueue(p); }));
        cm.Items.Add(Item(L("🎧 Слушать в наушниках"), () => m.ToggleCue(it)));
        cm.Items.Add(new Separator());
        cm.Items.Add(Item(L("Добавить в сценарий"), () => m.AddToRundown(it)));
        var add = new MenuItem { Header = L("Добавить в плейлист") };
        foreach (var p in m.State.Playlists.Where(p => p.Id != m.SelectedPlaylist)) { var id = p.Id; add.Items.Add(Item(p.Name, () => m.AddToPlaylist(id, sel))); }
        add.Items.Add(Item(L("Новый плейлист"), () => { var pl = m.NewPlaylist(); m.AddToPlaylist(pl.Id, sel); }));
        cm.Items.Add(add);
        var pad = new MenuItem { Header = L("Назначить на тычку ({0})", m.BankName(m.Settings.CurrentBank)) };
        for (int i = 0; i < 30; i++) { int s = i; pad.Items.Add(Item($"{i + 1}  ·  {m.Pad(i)?.Name ?? "—"}", () => m.AssignPad(s, it.Path))); }
        cm.Items.Add(pad);
        cm.Items.Add(new Separator());
        cm.Items.Add(Item(L("✂ Обрезать тишину в начале и конце"), () => m.TrimSilence(it)));
        if (it.IsTrimmed) cm.Items.Add(Item(L("Сбросить обрезку"), () => m.ResetTrim(it)));
        cm.Items.Add(Item(K("Показать в Finder"), () => { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{it.Path}\""); } catch { } }));
        cm.Items.Add(new Separator());
        if (m.SelectedPlaylist != null) cm.Items.Add(Item(L("Убрать из плейлиста"), () => m.RemoveFromPlaylist(m.SelectedPlaylist, sel)));
        cm.Items.Add(Item(L("Убрать из медиатеки"), () => m.RemoveFromLibrary(sel)));
        return cm;
    }

    void OnDragMove(object s, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(null) - dragStart;
        if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        if (!(e.OriginalSource is DependencyObject src) || ItemsControl.ContainerFromElement(list, src) is not ListViewItem) return;
        var sel = Selected();
        if (sel.Count == 0) return;
        var data = new DataObject("taspa-paths", string.Join("\n", sel));
        data.SetData(DataFormats.FileDrop, sel.ToArray());
        DragDrop.DoDragDrop(list, data, DragDropEffects.Move | DragDropEffects.Copy);
    }

    void OnDrop(object s, DragEventArgs e)
    {
        string before = null;
        if (e.OriginalSource is DependencyObject src && ItemsControl.ContainerFromElement(list, src) is ListViewItem lvi && lvi.Content is TrackRow r)
        {
            before = r.Path;
            var p = e.GetPosition(lvi);
            if (p.Y > lvi.ActualHeight / 2)
            {
                var items = list.Items.Cast<TrackRow>().ToList();
                int i = items.IndexOf(r);
                before = i + 1 < items.Count ? items[i + 1].Path : null;
            }
        }
        if (e.Data.GetDataPresent("taspa-paths"))
        {
            var paths = ((string)e.Data.GetData("taspa-paths")).Split('\n').ToList();
            if (before != null && paths.Contains(before)) return;
            m.Move(m.SelectedPlaylist, paths, before);
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files) m.Import(files, m.SelectedPlaylist, before);
        e.Handled = true;
    }

    public static void ShowQueue(FrameworkElement anchor)
    {
        var m = AppModel.Shared;
        var p = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        var col = new StackPanel { Width = 360 };
        col.Children.Add(Row(8, Caps(L("ОЧЕРЕДЬ"), Theme.Accent), Btn(L("Очистить"), () => { m.Queue.Clear(); m.Touch(); p.IsOpen = false; }, size: 11)));
        if (m.Queue.Count == 0) col.Children.Add(T(L("Очередь пуста.\nПравый клик по треку → «Играть следующим» или «В очередь»."), 12, Theme.Muted, wrap: TextWrapping.Wrap));
        int n = 1;
        foreach (var q in m.Queue.ToList())
        {
            var path = q;
            col.Children.Add(Cols((T($"{n++}. {m.Item(q)?.Name}", 12), Star()), (Btn("✕", () => { m.RemoveFromQueue(path); p.IsOpen = false; }, size: 10, pad: new Thickness(6, 1, 6, 1)), Auto)));
        }
        p.Child = Card(col);
        p.IsOpen = true;
    }

    public void Refresh()
    {
        // вкладки плейлистов
        tabs.Children.Clear();
        tabs.Children.Add(Tab(L("Вся музыка"), m.Music.Count(), m.SelectedPlaylist == null, () => { m.SelectedPlaylist = null; m.Touch(); }, null));
        foreach (var p in m.State.Playlists)
        {
            var id = p.Id;
            tabs.Children.Add(Tab(p.Name, p.Paths.Count, m.SelectedPlaylist == id, () => { m.SelectedPlaylist = id; m.Touch(); }, p));
        }
        var plus = Btn("+", () => { var name = Ask(L("Название плейлиста"), L("Новый плейлист")); if (name != null) m.NewPlaylist(name); }, size: 13, tip: L("Новый плейлист. Готовый плейлист AIMP (.aimppl4), M3U или PLS просто перетащи в окно"));
        plus.Margin = new Thickness(0, 0, 4, 4);
        tabs.Children.Add(plus);

        var paths = m.ListPaths(m.SelectedPlaylist);
        var q = search.Text.Trim();
        var rows = new List<TrackRow>();
        int no = 0;
        double sum = 0;
        foreach (var p in paths)
        {
            var it = m.Item(p);
            if (it == null) continue;
            no++;
            sum += it.Duration ?? 0;
            if (q.Length > 0 && !it.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !it.Folder.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            int qi = m.Queue.IndexOf(p);
            rows.Add(new TrackRow
            {
                No = no, Title = it.Name + (it.IsTrimmed ? "  ✂" : ""), Folder = it.Folder, Dur = Fmt.Time(it.Duration), Path = p,
                Mark = m.NowPlaying?.Path == p ? (m.IsPlaying ? "▶" : "❚❚") : qi >= 0 ? $"{qi + 1}" : (it.Exists ? "" : "⚠")
            });
        }
        var key = string.Join("|", rows.Select(r => r.Path + r.Mark + r.Dur + r.Title));
        if (key != lastKey)
        {
            var sel = Selected();
            list.ItemsSource = rows;
            foreach (var r in rows.Where(r => sel.Contains(r.Path))) list.SelectedItems.Add(r);
            lastKey = key;
        }
        total.Text = L("{0} треков · {1}", no, Fmt.Time(sum));
        empty.Text = rows.Count > 0 ? "" : q.Length > 0 ? L("Ничего не найдено") : K(m.SelectedPlaylist == null ? "Перетащи сюда музыку, целую папку\nили плейлист AIMP (.aimppl4, .m3u, .pls)" : "Плейлист пуст.\nПеретащи сюда треки из «Всей музыки» или файлы из Finder");
        // очередь справа
        queuePanel.Children.Clear();
        if (m.Queue.Count == 0) queuePanel.Children.Add(T(L("Очередь пуста.\nПравый клик по треку → «Играть следующим» или «В очередь»."), 11, Theme.Muted, wrap: TextWrapping.Wrap));
        int k = 1;
        foreach (var p in m.Queue) queuePanel.Children.Add(T($"{k++}. {m.Item(p)?.Name}", 12));
        Deck.Refresh();
    }

    Button Tab(string title, int count, bool selected, Action click, Playlist p)
    {
        var b = Btn(Row(5, T(title, 12, weight: selected ? FontWeights.Bold : FontWeights.Normal), T(count.ToString(), 10, selected ? Theme.Text : Theme.Muted)), click, selected ? Theme.AccentDim : Theme.Raised);
        b.Margin = new Thickness(0, 0, 4, 4);
        b.AllowDrop = true;
        b.Drop += (_, e) =>
        {
            var paths = e.Data.GetDataPresent("taspa-paths") ? ((string)e.Data.GetData("taspa-paths")).Split('\n').ToList() : (e.Data.GetData(DataFormats.FileDrop) as string[])?.ToList();
            if (paths == null) return;
            if (p != null) { if (e.Data.GetDataPresent("taspa-paths")) m.AddToPlaylist(p.Id, paths); else m.Import(paths, p.Id); }
            else if (!e.Data.GetDataPresent("taspa-paths")) m.Import(paths, null);
            e.Handled = true;
        };
        if (p != null)
        {
            var cm = new ContextMenu();
            cm.Items.Add(Item(L("Переименовать…"), () => { var n = Ask(L("Название плейлиста"), p.Name); if (n != null) m.RenamePlaylist(p.Id, n); }));
            cm.Items.Add(Item(L("Сохранить как M3U…"), () =>
            {
                var d = new SaveFileDialog { FileName = p.Name + ".m3u8", Filter = "M3U|*.m3u8;*.m3u", Title = L("Сохранить плейлист") };
                if (d.ShowDialog() != true) return;
                try { PlaylistImporter.SaveM3U(d.FileName, p.Paths, x => m.Item(x)?.Duration); m.SetStatus(L("Плейлист сохранён: {0}", Path.GetFileName(d.FileName))); }
                catch (Exception ex) { m.SetStatus(L("Не удалось сохранить плейлист: {0}", ex.Message)); }
            }));
            cm.Items.Add(Item(L("Удалить плейлист"), () => m.DeletePlaylist(p.Id)));
            b.ContextMenu = cm;
        }
        else
        {
            var cm = new ContextMenu();
            foreach (var f in m.Settings.WatchFolders.ToList()) { var ff = f; cm.Items.Add(Item(L("Перестать следить: {0}", Path.GetFileName(f)), () => m.StopWatching(ff))); }
            if (cm.Items.Count > 0) { b.ContextMenu = cm; b.ToolTip = L("Слежу за папками: {0}", m.Settings.WatchFolders.Count) + "\n" + L("Новые файлы в этих папках сами появляются в «Всей музыке»"); }
        }
        return b;
    }

    public void Tick() => Deck.Tick();
}
