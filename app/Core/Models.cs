using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using static TaspaMix.Loc;

namespace TaspaMix;

public enum MediaKind { audio, video, presentation }

public static class Formats
{
    public static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase)
    { "mp3", "wav", "aif", "aiff", "aifc", "m4a", "m4b", "aac", "flac", "wma", "ogg", "oga", "mp2", "mp1", "ac3", "au", "snd", "opus", "caf" };
    public static readonly HashSet<string> Playlist = new(StringComparer.OrdinalIgnoreCase) { "aimppl4", "aimppl", "m3u", "m3u8", "pls", "cue", "xspf" };
    public static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase) { "mp4", "mov", "m4v", "wmv", "avi", "mkv", "mpg", "mpeg", "ts", "3gp", "webm" };
    public static readonly HashSet<string> Presentation = new(StringComparer.OrdinalIgnoreCase) { "pptx", "ppt", "key", "pps", "ppsx", "pdf", "odp" };
    public static readonly HashSet<string> Image = new(StringComparer.OrdinalIgnoreCase) { "jpg", "jpeg", "png", "heic", "bmp", "gif", "tif", "tiff", "webp" };

    public static string Ext(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    public static MediaKind? Detect(string path)
    {
        var e = Ext(path);
        if (Audio.Contains(e)) return MediaKind.audio;
        if (Video.Contains(e) || Image.Contains(e)) return MediaKind.video;
        if (Presentation.Contains(e)) return MediaKind.presentation;
        return null;
    }

    public static string KindTitle(MediaKind k) => k switch { MediaKind.audio => L("Аудио"), MediaKind.video => L("Видео"), _ => L("Презентация") };
}

public enum InputKind { video, photo, photos, color, ndi }

public class MediaItem
{
    public string Path { get; set; } = "";
    public MediaKind Kind { get; set; }
    public double? Duration { get; set; }
    public double? StartAt { get; set; }
    public double? EndAt { get; set; }

    [JsonIgnore] public string Id => Path;
    [JsonIgnore] public bool IsTrimmed => (StartAt ?? 0) > 0.05 || EndAt != null;

    [JsonIgnore]
    public InputKind InputKind
    {
        get
        {
            if (Path.StartsWith("photos:")) return InputKind.photos;
            if (Path.StartsWith("color:")) return InputKind.color;
            if (Path.StartsWith("ndi:")) return InputKind.ndi;
            return Formats.Image.Contains(Formats.Ext(Path)) ? InputKind.photo : InputKind.video;
        }
    }
    [JsonIgnore] public bool IsVirtual => InputKind is InputKind.photos or InputKind.color or InputKind.ndi;
    [JsonIgnore] public string Payload => Path.Contains(':') && IsVirtual ? Path[(Path.IndexOf(':') + 1)..] : Path;

    [JsonIgnore]
    public string Name => InputKind switch
    {
        InputKind.photos => L("Фото · ") + System.IO.Path.GetFileName(Payload.TrimEnd('\\', '/')),
        InputKind.color => L("Цвет · ") + ColorInputs.Title(Payload),
        InputKind.ndi => "NDI · " + Payload,
        _ => System.IO.Path.GetFileNameWithoutExtension(Path)
    };
    [JsonIgnore] public string Folder => IsVirtual ? L("Входы") : System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path) ?? "");
    [JsonIgnore]
    public bool Exists => InputKind switch
    {
        InputKind.ndi or InputKind.color => true,
        InputKind.photos => Directory.Exists(Payload),
        _ => File.Exists(Path)
    };
}

public class Playlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public string Name { get; set; } = "";
    public List<string> Paths { get; set; } = new();
}

public enum PadMode { once, loop, hold }

public class PadConfig
{
    public string Path { get; set; } = "";
    public PadMode Mode { get; set; } = PadMode.once;
    public float Volume { get; set; } = 1;
    public int Color { get; set; }
    public string Title { get; set; }
    [JsonIgnore] public string Name => string.IsNullOrEmpty(Title) ? System.IO.Path.GetFileNameWithoutExtension(Path) : Title;
    public static string ModeTitle(PadMode m) => m switch { PadMode.loop => L("По кругу"), PadMode.hold => L("Пока держишь"), _ => L("Один раз") };
}

public enum RundownKind { track, video, presentation, note }

public class RundownStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public string Title { get; set; } = "";
    public RundownKind Kind { get; set; }
    public string Path { get; set; }
    public string Time { get; set; } = "";
    public string Note { get; set; } = "";
}

public enum RepeatMode { off, all, one }
public enum Transition { cut, fade, dissolve }
public enum PresentationApp { builtin, auto, powerpoint, keynote }
public enum VideoEndBehavior { black, logo, freeze }

public class MIDIBinding
{
    public byte Status { get; set; }
    public byte Channel { get; set; }
    public byte Number { get; set; }
    [JsonIgnore] public string Label => L("{0} {1} · кан. {2}", Status == 0xB0 ? "CC" : L("Нота"), Number, Channel + 1);
}

public class AppSettings
{
    public bool DuckEnabled { get; set; } = true;
    public double DuckLevel { get; set; } = 0.35;
    public bool AutoAdvance { get; set; } = true;
    public bool FadeMusicOnVideo { get; set; } = true;
    public string OutputDisplay { get; set; }
    public PresentationApp PresentationApp { get; set; } = PresentationApp.builtin;
    public VideoEndBehavior VideoEnd { get; set; } = VideoEndBehavior.black;
    public Transition Transition { get; set; } = Transition.fade;
    public double TransitionDuration { get; set; } = 1.0;
    public double MusicVolume { get; set; } = 1;
    public double PadVolume { get; set; } = 1;
    public string HallDeviceUID { get; set; }
    public string CueDeviceUID { get; set; }
    public bool LimiterEnabled { get; set; } = true;
    public double Crossfade { get; set; } = 4;
    public bool CrossfadeOnManual { get; set; } = true;
    public RepeatMode RepeatMode { get; set; } = RepeatMode.off;
    public bool Shuffle { get; set; }
    public bool EqEnabled { get; set; }
    public List<double> EqGains { get; set; } = Enumerable.Repeat(0.0, 10).ToList();
    public double EqPreamp { get; set; }
    public bool Normalize { get; set; }
    public double Tempo { get; set; } = 1;
    public double Pitch { get; set; }
    public List<string> WatchFolders { get; set; } = new();
    public List<string> VideoLoop { get; set; } = new();
    public double PhotoInterval { get; set; } = 5;
    public double PadFadeOut { get; set; } = 0.3;
    public List<string> PadBankNames { get; set; } = new() { "Основные", "Свадьба", "Конкурсы", "Разное" };
    public int CurrentBank { get; set; }
    public bool TimerBeep { get; set; } = true;
    public bool TimerCorner { get; set; }
    public Dictionary<string, MIDIBinding> Midi { get; set; } = new();
    public bool ShowPads { get; set; } = true;

    public void Fix()
    {
        if (EqGains == null || EqGains.Count != 10) EqGains = Enumerable.Repeat(0.0, 10).ToList();
        PadBankNames ??= new();
        var d = new[] { "Основные", "Свадьба", "Конкурсы", "Разное" };
        while (PadBankNames.Count < 4) PadBankNames.Add(d[PadBankNames.Count]);
        CurrentBank = Math.Clamp(CurrentBank, 0, 3);
        WatchFolders ??= new(); VideoLoop ??= new(); Midi ??= new();
        Tempo = 1; Pitch = 0;
    }
}

public class SavedState
{
    public List<MediaItem> Items { get; set; } = new();
    public List<Playlist> Playlists { get; set; } = new();
    public Dictionary<string, PadConfig> Pads { get; set; } = new();
    public AppSettings Settings { get; set; } = new();
    public List<RundownStep> Rundown { get; set; } = new();
    public string WheelText { get; set; } = "";
    public List<string> TitlePresets { get; set; } = new();
}

/// Папка данных: %APPDATA%\taspaMIX
public static class Store
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "taspaMIX");
    static readonly string StateFile = Path.Combine(Dir, "state.json");
    static readonly string AppFile = Path.Combine(Dir, "app.json");

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public static SavedState Load()
    {
        try
        {
            if (File.Exists(StateFile))
            {
                var s = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(StateFile), Json) ?? new();
                s.Settings ??= new(); s.Settings.Fix();
                s.Items ??= new(); s.Playlists ??= new(); s.Pads ??= new(); s.Rundown ??= new(); s.TitlePresets ??= new();
                return s;
            }
        }
        catch { }
        return new SavedState();
    }

    public static string Save(SavedState s)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = StateFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, StateFile, true);
            return null;
        }
        catch (Exception e) { return e.Message; }
    }

    static Dictionary<string, string> ReadApp()
    {
        try { if (File.Exists(AppFile)) return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(AppFile)) ?? new(); }
        catch { }
        return new();
    }

    public static string ReadSetting(string key) => ReadApp().TryGetValue(key, out var v) ? v : null;

    public static void WriteSetting(string key, string value)
    {
        try
        {
            var d = ReadApp();
            if (value == null) d.Remove(key); else d[key] = value;
            Directory.CreateDirectory(Dir);
            File.WriteAllText(AppFile, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

public static class Fmt
{
    public static string Time(double? seconds)
    {
        if (seconds is not double s || double.IsNaN(s) || double.IsInfinity(s) || s < 0) return "--:--";
        int t = (int)Math.Floor(s);
        return t >= 3600 ? $"{t / 3600}:{t % 3600 / 60:00}:{t % 60:00}" : $"{t / 60:00}:{t % 60:00}";
    }
}

/// Цветные входы (фон, хромакей)
public static class ColorInputs
{
    public static readonly (string Hex, string Title)[] All =
    {
        ("000000", "Чёрный"), ("FFFFFF", "Белый"), ("0B3B3F", "Бирюзовый тёмный"), ("D4A017", "Золотой"),
        ("6B1E2E", "Бордовый"), ("00B140", "Хромакей зелёный"), ("0047BB", "Хромакей синий"),
    };
    public static string Title(string hex) => L(All.FirstOrDefault(c => c.Hex.Equals(hex, StringComparison.OrdinalIgnoreCase)).Title ?? "#" + hex);
}
