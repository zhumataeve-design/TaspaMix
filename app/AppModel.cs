using System.IO;
using System.Windows;
using System.Windows.Threading;
using static TaspaMix.Loc;

namespace TaspaMix;

public enum Screen { music, video, games, rundown }

/// Всё состояние программы: медиатека, плейлисты, очередь, тычки, сценарий, настройки
public sealed class AppModel
{
    public static AppModel Shared { get; private set; }
    public SavedState State { get; }
    public AppSettings Settings => State.Settings;
    public AudioEngine Audio { get; private set; }
    public VideoController Video { get; set; }
    public SlideShow Slides { get; set; }
    public PresentationController Presentation { get; } = new();

    public event Action Changed;          // списки, плейлисты, настройки
    public event Action PadsChanged;
    public event Action<string> StatusChanged;
    public string Status { get; private set; } = "";

    public Screen Screen = Screen.music;
    public string SelectedPlaylist;       // null — «Вся музыка»
    public MediaItem NowPlaying { get; private set; }
    public string NowPlayingList;         // из какого списка играем
    public readonly List<string> Queue = new();
    public bool StopAfterCurrent;
    public int RundownIndex = -1;
    public string SelectedVideo, SelectedPresentation;

    readonly DispatcherTimer saveTimer, watchTimer;
    readonly Random rng = new();
    readonly List<string> history = new();
    readonly Dictionary<string, HashSet<string>> watchKnown = new();

    public AppModel()
    {
        Shared = this;
        State = Store.Load();
        Audio = new AudioEngine(Settings.HallDeviceUID);
        Audio.CueDeviceId = Settings.CueDeviceUID;
        ApplyAudioSettings();
        Audio.TrackFinished += OnTrackFinished;
        Audio.PadEnded += _ => PadsChanged?.Invoke();
        if (Audio.LastError != null) SetStatus(L("Аудио не запускается: {0}", Audio.LastError));
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); SaveNow(); };
        watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        watchTimer.Tick += (_, _) => CheckWatchFolders();
        watchTimer.Start();
        foreach (var f in Settings.WatchFolders) watchKnown[f] = ScanAudio(f).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Waveform.Ready += p => { if (NowPlaying?.Path == p) ApplyNormalize(); };
        foreach (var i in State.Items.Where(i => i.Kind == MediaKind.audio && i.Duration == null).Take(400)) FillDuration(i);
    }

    public void ApplyAudioSettings()
    {
        Audio.SetMusicVolume(Settings.MusicVolume);
        Audio.SetPadVolume(Settings.PadVolume);
        Audio.SetDuck(Settings.DuckEnabled, Settings.DuckLevel);
        Audio.Limiter.Enabled = Settings.LimiterEnabled;
        Audio.PadFadeOut = Settings.PadFadeOut;
        Audio.SetEq(Settings.EqEnabled, Settings.EqGains, Settings.EqPreamp);
        Audio.SetTempoPitch(Settings.Tempo, Settings.Pitch);
        ApplyNormalize();
    }

    void ApplyNormalize() => Audio.SetNormalizeGain(Settings.Normalize && NowPlaying != null ? Waveform.NormalizeGain(NowPlaying.Path) : 1);

    public void SetStatus(string s) { Status = s; StatusChanged?.Invoke(s); }
    public void Touch() { Changed?.Invoke(); ScheduleSave(); }
    public void ScheduleSave() { saveTimer.Stop(); saveTimer.Start(); }
    public void SaveNow() { var e = Store.Save(State); if (e != null) SetStatus(L("Не удалось сохранить: {0}", e)); }

    // MARK: Медиатека

    public IEnumerable<MediaItem> Music => State.Items.Where(i => i.Kind == MediaKind.audio);
    public IEnumerable<MediaItem> Videos => State.Items.Where(i => i.Kind == MediaKind.video);
    public IEnumerable<MediaItem> Presentations => State.Items.Where(i => i.Kind == MediaKind.presentation);
    public MediaItem Item(string path) => State.Items.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
    public Playlist PlaylistById(string id) => State.Playlists.FirstOrDefault(p => p.Id == id);

    /// Пути текущего музыкального списка (вся музыка или плейлист)
    public List<string> ListPaths(string playlistId) =>
        playlistId == null ? Music.Select(i => i.Path).ToList() : PlaylistById(playlistId)?.Paths.Where(p => Item(p) != null).ToList() ?? new();

    public static IEnumerable<string> ScanAudio(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => Formats.Audio.Contains(Formats.Ext(f))).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    static bool IsPhotoFolder(string dir)
    {
        try
        {
            var files = Directory.EnumerateFiles(dir).Where(f => !Path.GetFileName(f).StartsWith(".")).ToList();
            return files.Count > 0 && files.All(f => Formats.Image.Contains(Formats.Ext(f)));
        }
        catch { return false; }
    }

    MediaItem AddItem(string path, MediaKind kind)
    {
        var existing = Item(path);
        if (existing != null) return existing;
        var it = new MediaItem { Path = path, Kind = kind };
        State.Items.Add(it);
        if (kind == MediaKind.audio) FillDuration(it);
        return it;
    }

    void FillDuration(MediaItem it)
    {
        var path = it.Path;
        Task.Run(() =>
        {
            double d = AudioSource.DurationOf(path);
            Application.Current?.Dispatcher.BeginInvoke(() => { if (d > 0) { it.Duration = d; Changed?.Invoke(); ScheduleSave(); } });
        });
    }

    /// Файлы и папки, брошенные в окно или выбранные кнопкой «Добавить».
    /// toPlaylist — класть музыку в этот плейлист (null — только во «Всю музыку»); before — вставить перед этим треком
    public void Import(IEnumerable<string> paths, string toPlaylist = null, string before = null, bool quiet = false)
    {
        var music = new List<string>();
        int added = 0, playlists = 0;
        string note = "";
        foreach (var raw in paths)
        {
            if (Directory.Exists(raw))
            {
                if (IsPhotoFolder(raw))
                {
                    var n = Directory.EnumerateFiles(raw).Count();
                    AddItem("photos:" + raw, MediaKind.video);
                    note = L("Слайд-шоу из папки «{0}»: {1} фото", Path.GetFileName(raw), n);
                    added++;
                    continue;
                }
                foreach (var f in Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var k = Formats.Detect(f);
                    if (k == MediaKind.audio) { music.Add(f); }
                    else if (k == MediaKind.video && !Formats.Image.Contains(Formats.Ext(f))) { AddItem(f, MediaKind.video); added++; }
                    else if (k == MediaKind.presentation) { AddItem(f, MediaKind.presentation); added++; }
                }
                if (!Settings.WatchFolders.Contains(raw, StringComparer.OrdinalIgnoreCase) && ScanAudio(raw).Any())
                {
                    Settings.WatchFolders.Add(raw);
                    watchKnown[raw] = ScanAudio(raw).ToHashSet(StringComparer.OrdinalIgnoreCase);
                }
                continue;
            }
            if (!File.Exists(raw)) continue;
            var ext = Formats.Ext(raw);
            if (Formats.Playlist.Contains(ext))
            {
                var list = PlaylistImporter.Read(raw, out int missing);
                var pl = new Playlist { Name = Path.GetFileNameWithoutExtension(raw) };
                foreach (var p in list) { if (Formats.Audio.Contains(Formats.Ext(p))) { AddItem(p, MediaKind.audio); pl.Paths.Add(p); } }
                State.Playlists.Add(pl);
                SelectedPlaylist = pl.Id;
                note += L(" • плейлист «{0}»: найдено {1}", pl.Name, list.Count) + (missing > 0 ? L(", не найдено {0}", missing) : "");
                playlists++;
                continue;
            }
            var kind = Formats.Detect(raw);
            if (kind == MediaKind.audio) music.Add(raw);
            else if (kind != null) { AddItem(raw, kind.Value); added++; }
        }
        if (music.Count > 0)
        {
            foreach (var m in music) AddItem(m, MediaKind.audio);
            InsertInto(toPlaylist, music, before);
            added += music.Count;
        }
        if (!quiet || added > 0) SetStatus((added > 0 || playlists > 0 ? L("Добавлено файлов: {0}", added) : L("Неподдерживаемый формат")) + note);
        Touch();
    }

    /// Вставить/переместить треки в список (null — «Вся музыка») перед before (null — в конец)
    public void InsertInto(string playlistId, List<string> paths, string before)
    {
        if (playlistId == null)
        {
            var items = paths.Select(Item).Where(i => i != null).ToList();
            if (before == null && items.All(i => State.Items.Contains(i)) && paths.Count > 0 && !IsReorder(paths)) return;
            foreach (var i in items) State.Items.Remove(i);
            int at = before != null ? State.Items.FindIndex(i => string.Equals(i.Path, before, StringComparison.OrdinalIgnoreCase)) : -1;
            if (at < 0) State.Items.AddRange(items); else State.Items.InsertRange(at, items);
            return;
        }
        var pl = PlaylistById(playlistId);
        if (pl == null) return;
        foreach (var p in paths) pl.Paths.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
        int idx = before != null ? pl.Paths.FindIndex(x => string.Equals(x, before, StringComparison.OrdinalIgnoreCase)) : -1;
        if (idx < 0) pl.Paths.AddRange(paths); else pl.Paths.InsertRange(idx, paths);
    }

    bool reorderFlag;
    bool IsReorder(List<string> _) { var r = reorderFlag; reorderFlag = false; return r; }

    /// Перетаскивание строк внутри списка
    public void Move(string playlistId, List<string> paths, string before)
    {
        reorderFlag = true;
        InsertInto(playlistId, paths, before);
        SetStatus(playlistId == null ? L("Перемещено треков: {0}", paths.Count) : L("Перемещено в плейлисте «{0}»", PlaylistById(playlistId)?.Name));
        Touch();
    }

    public void RemoveFromLibrary(IEnumerable<string> paths)
    {
        var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        State.Items.RemoveAll(i => set.Contains(i.Path));
        foreach (var p in State.Playlists) p.Paths.RemoveAll(set.Contains);
        Queue.RemoveAll(set.Contains);
        Touch();
    }

    public void RemoveFromPlaylist(string id, IEnumerable<string> paths)
    {
        var pl = PlaylistById(id); if (pl == null) return;
        var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        pl.Paths.RemoveAll(set.Contains);
        Touch();
    }

    public void AddToPlaylist(string id, IEnumerable<string> paths)
    {
        var pl = PlaylistById(id); if (pl == null) return;
        int n = 0;
        foreach (var p in paths) if (!pl.Paths.Contains(p, StringComparer.OrdinalIgnoreCase)) { pl.Paths.Add(p); n++; }
        SetStatus(n > 0 ? L("В плейлист «{0}» добавлено: {1}", pl.Name, n) : L("Уже есть в «{0}»", pl.Name));
        Touch();
    }

    public Playlist NewPlaylist(string name = null)
    {
        var pl = new Playlist { Name = name ?? L("Новый плейлист") };
        State.Playlists.Add(pl);
        SelectedPlaylist = pl.Id;
        Touch();
        return pl;
    }

    public void RenamePlaylist(string id, string name) { var p = PlaylistById(id); if (p != null && !string.IsNullOrWhiteSpace(name)) { p.Name = name.Trim(); Touch(); } }
    public void DeletePlaylist(string id) { State.Playlists.RemoveAll(p => p.Id == id); if (SelectedPlaylist == id) SelectedPlaylist = null; Touch(); }

    public void SortList(string id, string by)
    {
        Func<string, object> key = by switch
        {
            "folder" => p => Item(p)?.Folder + "/" + Path.GetFileName(p),
            "duration" => p => Item(p)?.Duration ?? 0,
            "shuffle" => _ => rng.Next(),
            _ => p => Path.GetFileNameWithoutExtension(p)
        };
        if (id == null)
        {
            var music = Music.ToList();
            var sorted = music.OrderBy(i => key(i.Path)).ToList();
            State.Items.RemoveAll(i => i.Kind == MediaKind.audio);
            State.Items.InsertRange(0, sorted);
        }
        else if (PlaylistById(id) is Playlist pl) pl.Paths = pl.Paths.OrderBy(key).ToList();
        Touch();
    }

    void CheckWatchFolders()
    {
        foreach (var f in Settings.WatchFolders.ToList())
        {
            if (!Directory.Exists(f)) continue;
            var now = ScanAudio(f).ToList();
            if (!watchKnown.TryGetValue(f, out var known)) { watchKnown[f] = now.ToHashSet(StringComparer.OrdinalIgnoreCase); continue; }
            var fresh = now.Where(p => !known.Contains(p)).ToList();
            if (fresh.Count == 0) continue;
            foreach (var p in fresh) { known.Add(p); AddItem(p, MediaKind.audio); }
            SetStatus(L("Новые файлы из папки: {0} — {1}", Path.GetFileName(f), fresh.Count));
            Touch();
        }
    }

    public void StopWatching(string f) { Settings.WatchFolders.RemoveAll(x => x == f); watchKnown.Remove(f); Touch(); }

    // MARK: Воспроизведение

    public bool IsPlaying => Audio.Deck.Playing;
    public double Position => Audio.Deck.Position;
    public double Duration => Audio.Deck.Duration;

    public void Play(MediaItem item, string fromList, bool manual = true)
    {
        if (item == null) return;
        if (!item.Exists) { SetStatus(L("Файл не найден: {0}", item.Name)); return; }
        double xf = (manual && !Settings.CrossfadeOnManual) ? 0 : Settings.Crossfade;
        var prev = NowPlaying;
        if (!Audio.PlayTrack(item.Path, item.StartAt ?? 0, item.EndAt ?? 0, xf, out var err))
        {
            SetStatus(L("Не удалось открыть «{0}»: {1}", item.Name, err));
            return;
        }
        if (prev != null && prev != item) { history.Add(prev.Path); if (history.Count > 200) history.RemoveAt(0); }
        NowPlaying = item;
        NowPlayingList = fromList;
        Queue.RemoveAll(p => string.Equals(p, item.Path, StringComparison.OrdinalIgnoreCase));
        Waveform.Get(item.Path);
        ApplyNormalize();
        if (xf > 0 && prev != null && prev != item) SetStatus(L("♫ Плавный переход → {0}", item.Name));
        Changed?.Invoke();
    }

    public void TogglePlay()
    {
        var d = Audio.Deck;
        if (d.Playing) { d.Pause(); }
        else if (d.Path != null) { d.SetGain(1); d.Play(); }
        else
        {
            var list = ListPaths(SelectedPlaylist);
            var first = Item(list.FirstOrDefault());
            if (first != null) Play(first, SelectedPlaylist);
        }
        Changed?.Invoke();
    }

    public void StopMusic() { Audio.StopMusic(); Audio.Deck.Seek(NowPlaying?.StartAt ?? 0); Changed?.Invoke(); }
    public void Fade() => Audio.Fade();
    public void Seek(double t) { Audio.Deck.Seek(t); }

    string NextPath(bool auto)
    {
        if (Queue.Count > 0) return Queue[0];
        var list = ListPaths(NowPlayingList);
        if (list.Count == 0) return null;
        if (Settings.RepeatMode == RepeatMode.one && auto && NowPlaying != null) return NowPlaying.Path;
        if (Settings.Shuffle)
        {
            var pool = list.Where(p => p != NowPlaying?.Path).ToList();
            return pool.Count == 0 ? null : pool[rng.Next(pool.Count)];
        }
        int i = NowPlaying == null ? -1 : list.FindIndex(p => string.Equals(p, NowPlaying.Path, StringComparison.OrdinalIgnoreCase));
        if (i + 1 < list.Count) return list[i + 1];
        return Settings.RepeatMode == RepeatMode.all ? list[0] : null;
    }

    public void PlayNext(bool auto = false)
    {
        var p = NextPath(auto);
        if (p == null) { SetStatus(L("Это последний трек в списке")); return; }
        var it = Item(p);
        if (it == null) { Queue.Remove(p); return; }
        Play(it, NowPlayingList ?? SelectedPlaylist, manual: !auto);
        SetStatus(auto ? L("♫ Плавно дальше: {0}", it.Name) : L("♫ Дальше: {0}", it.Name));
    }

    public void PlayPrevious()
    {
        if (Position > 3 || history.Count == 0) { Seek(NowPlaying?.StartAt ?? 0); return; }
        var p = history[^1]; history.RemoveAt(history.Count - 1);
        var it = Item(p);
        if (it != null) { var cur = NowPlaying; Play(it, NowPlayingList, true); if (cur != null) history.Remove(cur.Path); }
    }

    void OnTrackFinished()
    {
        if (StopAfterCurrent) { StopAfterCurrent = false; SetStatus(L("Остановлено после трека, как просили")); Changed?.Invoke(); return; }
        if (Settings.AutoAdvance) PlayNext(auto: true);
        Changed?.Invoke();
    }

    /// Автопереход с кроссфейдом: запустить следующий заранее, за crossfade секунд до конца
    public void Tick()
    {
        var d = Audio.Deck;
        if (!d.Playing || !Settings.AutoAdvance || Settings.Crossfade <= 0 || StopAfterCurrent || NowPlaying == null) return;
        double end = Math.Min(d.Duration, d.EndAt);
        if (end - d.Position <= Settings.Crossfade && end > Settings.Crossfade * 2 && !crossStarted)
        {
            crossStarted = true;
            var p = NextPath(true);
            if (p != null && Item(p) is MediaItem it && p != NowPlaying.Path) { Play(it, NowPlayingList, manual: false); SetStatus(L("♫ Плавно дальше: {0}", it.Name)); }
        }
        if (end - d.Position > Settings.Crossfade + 1) crossStarted = false;
    }
    bool crossStarted;

    public void PlayNextInQueue(string path) { Queue.Remove(path); Queue.Insert(0, path); SetStatus(L("Следующим сыграет: {0}", Item(path)?.Name)); Changed?.Invoke(); }
    public void AddToQueue(string path) { if (!Queue.Contains(path)) Queue.Add(path); SetStatus(L("В очереди ({0}): {1}", Queue.Count, Item(path)?.Name)); Changed?.Invoke(); }
    public void RemoveFromQueue(string path) { Queue.Remove(path); Changed?.Invoke(); }

    public void ToggleVocal() { Audio.Vocal = !Audio.Vocal; Changed?.Invoke(); }

    public void ToggleCue(MediaItem item)
    {
        item ??= NowPlaying;
        if (item == null) { SetStatus(L("Выбери трек, чтобы послушать его в наушниках")); return; }
        bool on = Audio.ToggleCue(item.Path, item.StartAt ?? 0);
        if (on && Audio.CueSameAsHall) SetStatus(L("CUE играет в системный выход. Выбери наушники: Настройки → Звук → «Выход наушников»"));
        Changed?.Invoke();
    }

    public void StopAll()
    {
        Audio.StopAll();
        Video?.StopAll();
        SetStatus(L("Всё остановлено"));
        Changed?.Invoke(); PadsChanged?.Invoke();
    }

    // MARK: Обрезка

    public void SetStart(MediaItem it, double t) { it.StartAt = t; SetStatus(L("Начало «{0}» — с {1}", it.Name, Fmt.Time(t))); Touch(); if (NowPlaying == it) Audio.Deck.EndAt = it.EndAt ?? double.MaxValue; }
    public void SetEnd(MediaItem it, double t) { it.EndAt = t; SetStatus(L("Конец «{0}» — на {1}", it.Name, Fmt.Time(t))); if (NowPlaying == it) Audio.Deck.EndAt = t; Touch(); }
    public void ResetTrim(MediaItem it) { it.StartAt = null; it.EndAt = null; if (NowPlaying == it) Audio.Deck.EndAt = double.MaxValue; SetStatus(L("Обрезка сброшена")); Touch(); }
    public void TrimSilence(MediaItem it)
    {
        var w = Waveform.Get(it.Path);
        if (w == null) { SetStatus(L("Готовлю слайды «{0}»… (первый раз 5–30 секунд)", it.Name).Replace(L("Готовлю слайды"), "…")); return; }
        it.StartAt = w.SilenceStart > 0.05 ? w.SilenceStart : null;
        it.EndAt = w.SilenceEnd < w.Duration - 0.1 ? w.SilenceEnd : null;
        if (NowPlaying == it) Audio.Deck.EndAt = it.EndAt ?? double.MaxValue;
        SetStatus(L("Тишина обрезана: старт {0}, конец {1}", Fmt.Time(it.StartAt ?? 0), Fmt.Time(it.EndAt ?? w.Duration)));
        Touch();
    }

    // MARK: Тычки (30 на банк, 4 банка)

    public static string PadKey(int bank, int slot) => (bank * 30 + slot).ToString();
    public PadConfig Pad(int slot) => State.Pads.TryGetValue(PadKey(Settings.CurrentBank, slot), out var p) ? p : null;
    int GlobalSlot(int slot) => Settings.CurrentBank * 30 + slot;
    public bool IsPadPlaying(int slot) => Audio.IsPadPlaying(GlobalSlot(slot));

    public void TriggerPad(int slot, bool keyDown = true)
    {
        var p = Pad(slot);
        if (p == null) { if (keyDown) SetStatus(L("Слот {0} пустой — кликни по нему, чтобы назначить звук", slot + 1)); return; }
        int g = GlobalSlot(slot);
        if (!keyDown) { if (p.Mode == PadMode.hold) Audio.StopPad(g); return; }
        if (Audio.IsPadPlaying(g)) { if (p.Mode != PadMode.hold) Audio.StopPad(g); PadsChanged?.Invoke(); return; }
        if (!File.Exists(p.Path)) { SetStatus(L("Файл тычки не найден: {0}", p.Name)); return; }
        if (!Audio.PlayPad(g, p.Path, p.Mode, p.Volume, out var err)) SetStatus(L("Не удалось воспроизвести тычку: {0}", err));
        PadsChanged?.Invoke();
    }

    public void AssignPad(int slot, string path)
    {
        if (!Formats.Audio.Contains(Formats.Ext(path))) { SetStatus(L("Для тычки нужен аудиофайл")); return; }
        var key = PadKey(Settings.CurrentBank, slot);
        var old = State.Pads.TryGetValue(key, out var o) ? o : null;
        State.Pads[key] = new PadConfig { Path = path, Mode = old?.Mode ?? PadMode.once, Volume = old?.Volume ?? 1, Color = old?.Color ?? 0 };
        SetStatus(L("Слот {0}: {1}", slot + 1, Path.GetFileNameWithoutExtension(path)));
        PadsChanged?.Invoke(); ScheduleSave();
    }

    public void ClearPad(int slot) { State.Pads.Remove(PadKey(Settings.CurrentBank, slot)); PadsChanged?.Invoke(); ScheduleSave(); }
    public void UpdatePad(int slot, Action<PadConfig> change) { var p = Pad(slot); if (p == null) return; change(p); PadsChanged?.Invoke(); ScheduleSave(); }

    public void SwitchBank(int delta)
    {
        Settings.CurrentBank = (Settings.CurrentBank + delta + 4) % 4;
        SetStatus(L("Банк тычек: {0}", BankName(Settings.CurrentBank)));
        PadsChanged?.Invoke(); ScheduleSave();
    }
    public void SelectBank(int b) { Settings.CurrentBank = b; PadsChanged?.Invoke(); ScheduleSave(); }
    public string BankName(int b) => L(Settings.PadBankNames[b]);

    // MARK: Сценарий

    public void AddToRundown(MediaItem it)
    {
        var kind = it.Kind switch { MediaKind.audio => RundownKind.track, MediaKind.video => RundownKind.video, _ => RundownKind.presentation };
        State.Rundown.Add(new RundownStep { Title = it.Name, Kind = kind, Path = it.Path });
        SetStatus(L("«{0}» добавлено в сценарий", it.Name));
        Touch();
    }

    public void RunStep(int index)
    {
        if (index < 0 || index >= State.Rundown.Count) return;
        RundownIndex = index;
        var s = State.Rundown[index];
        SetStatus(L("Сейчас: {0}", s.Title));
        if (s.Path != null)
        {
            var it = Item(s.Path) ?? new MediaItem { Path = s.Path, Kind = s.Kind == RundownKind.track ? MediaKind.audio : s.Kind == RundownKind.video ? MediaKind.video : MediaKind.presentation };
            if (!it.Exists) { SetStatus(L("Файл не найден: {0}", it.Name)); Changed?.Invoke(); return; }
            switch (s.Kind)
            {
                case RundownKind.track: Play(it, NowPlayingList); break;
                case RundownKind.video: Video?.Load(it, toPreview: false); break;
                case RundownKind.presentation: StartPresentation(it); break;
            }
        }
        Changed?.Invoke();
    }

    public void RundownNext()
    {
        if (State.Rundown.Count == 0) { SetStatus(L("Сценарий пуст — добавь шаги в разделе «Сценарий»")); return; }
        if (RundownIndex + 1 >= State.Rundown.Count) { SetStatus(L("Сценарий закончен 🎉")); return; }
        RunStep(RundownIndex + 1);
    }

    // MARK: Презентации

    public void StartPresentation(MediaItem it)
    {
        if (it == null) { SetStatus(L("Выбери презентацию")); return; }
        SelectedPresentation = it.Path;
        if (Settings.PresentationApp == PresentationApp.builtin || Formats.Ext(it.Path) == "pdf")
        {
            Slides?.Open(it.Path);
            Video?.ShowOutput();
        }
        else
        {
            var r = Presentation.Start(it.Path);
            SetStatus(r);
        }
        Changed?.Invoke();
    }

    public void SlideNext() { if (Slides?.Active == true) Slides.Next(); else Presentation.Next(); }
    public void SlidePrevious() { if (Slides?.Active == true) Slides.Previous(); else Presentation.Previous(); }

    // MARK: Удалённые команды (Stream Deck, MIDI)

    public void Perform(string cmd)
    {
        switch (cmd)
        {
            case "play": TogglePlay(); break;
            case "next": RundownNext(); break;
            case "take": Video?.Take(Settings.Transition); break;
            case "stop": StopAll(); break;
            case "fade": Fade(); break;
            case "cue": ToggleCue(null); break;
            case "vocal": ToggleVocal(); break;
            case "black": Video?.ToggleBlack(); break;
            case "logo": Video?.ToggleLogo(); break;
            case "slide-next": SlideNext(); break;
            case "slide-prev": SlidePrevious(); break;
            case "timer": Video?.Tools.ToggleTimer(); break;
            case "wheel": Video?.Tools.Spin(); break;
            case "title": Video?.Tools.ToggleTitle(); break;
            case "bank-next": SwitchBank(1); break;
            case "bank-prev": SwitchBank(-1); break;
            default:
                if (cmd.StartsWith("pad-") && int.TryParse(cmd[4..], out int n) && n >= 1 && n <= 30) TriggerPad(n - 1);
                else SetStatus(L("Неизвестная команда: {0}", cmd));
                break;
        }
    }

    public static readonly (string Id, string Title)[] RemoteCommands = BuildCommands();
    static (string, string)[] BuildCommands()
    {
        var l = new List<(string, string)>
        {
            ("play", L("Play / пауза")), ("next", L("Сценарий: далее")), ("take", L("На экран (Preview → вывод)")), ("stop", L("Стоп всё")),
            ("fade", L("Фейд музыки")), ("cue", L("CUE: слушать в наушниках")), ("vocal", L("VOCAL вкл/выкл")), ("black", L("Чёрный экран")),
            ("logo", L("Логотип")), ("slide-next", L("Слайд вперёд")), ("slide-prev", L("Слайд назад")), ("timer", L("Таймер старт/пауза")),
            ("wheel", L("Крутить колесо")), ("title", L("Титры показать/скрыть")), ("bank-next", L("Следующий банк тычек")), ("bank-prev", L("Предыдущий банк тычек")),
        };
        for (int i = 1; i <= 30; i++) l.Add(("pad-" + i, L("Тычка {0} (текущий банк)", i)));
        return l.ToArray();
    }

    public void Shutdown()
    {
        SaveNow();
        Video?.Shutdown();
        Audio.Dispose();
    }
}
