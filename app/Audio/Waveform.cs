using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TaspaMix;

public record WaveInfo(float[] Peaks, double Duration, double Rms, double SilenceStart, double SilenceEnd);

/// Волна трека, громкость (RMS) и тишина по краям — считается в фоне и кэшируется
public static class Waveform
{
    static readonly ConcurrentDictionary<string, WaveInfo> cache = new();
    static readonly ConcurrentDictionary<string, bool> running = new();
    public static event Action<string> Ready;

    public static WaveInfo Get(string path)
    {
        if (path == null) return null;
        if (cache.TryGetValue(path, out var w)) return w;
        if (running.TryAdd(path, true))
            Task.Run(() =>
            {
                var info = Compute(path);
                if (info != null) cache[path] = info;
                running.TryRemove(path, out _);
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Ready?.Invoke(path));
            });
        return null;
    }

    static WaveInfo Compute(string path, int points = 900)
    {
        try
        {
            using var s = new AudioSource(path, 11025);
            double dur = s.Duration.TotalSeconds;
            if (dur <= 0) return null;
            long totalFrames = (long)(dur * 11025);
            long per = Math.Max(1, totalFrames / points);
            var peaks = new List<float>(points + 8);
            var buf = new float[8192];
            float pk = 0; long count = 0; double sum = 0; long all = 0;
            var frameLevels = new List<float>();
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                for (int i = 0; i + 1 < n; i += 2)
                {
                    float a = Math.Max(Math.Abs(buf[i]), Math.Abs(buf[i + 1]));
                    if (a > pk) pk = a;
                    sum += buf[i] * buf[i]; all++;
                    if (++count >= per) { peaks.Add(pk); frameLevels.Add(pk); pk = 0; count = 0; }
                }
            }
            if (peaks.Count == 0) return null;
            double rms = Math.Sqrt(sum / Math.Max(1, all));
            double step = dur / peaks.Count;
            int first = peaks.FindIndex(p => p > 0.02f), last = peaks.FindLastIndex(p => p > 0.02f);
            double ss = first > 0 ? first * step : 0, se = last >= 0 && last < peaks.Count - 1 ? (last + 1) * step : dur;
            return new WaveInfo(peaks.ToArray(), dur, rms, ss, se);
        }
        catch { return null; }
    }

    /// Множитель громкости для выравнивания (цель ≈ −16 dBFS RMS)
    public static float NormalizeGain(string path)
    {
        var w = Get(path);
        if (w == null || w.Rms <= 0.0001) return 1;
        return (float)Math.Clamp(0.16 / w.Rms, 0.5, 2.0);
    }
}

/// Импорт плейлистов AIMP (.aimppl4), M3U/M3U8, PLS, XSPF, CUE
public static class PlaylistImporter
{
    public static List<string> Read(string file, out int missing)
    {
        missing = 0;
        var result = new List<string>();
        string dir = Path.GetDirectoryName(file) ?? "";
        IEnumerable<string> raw;
        var ext = Formats.Ext(file);
        string text = ReadText(file);
        switch (ext)
        {
            case "pls":
                raw = text.Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"^File\d+=", RegexOptions.IgnoreCase)).Select(l => l[(l.IndexOf('=') + 1)..]);
                break;
            case "xspf":
                try { raw = XDocument.Parse(text).Descendants().Where(e => e.Name.LocalName == "location").Select(e => Uri.TryCreate(e.Value, UriKind.Absolute, out var u) && u.IsFile ? u.LocalPath : Uri.UnescapeDataString(e.Value)).ToList(); }
                catch { raw = Array.Empty<string>(); }
                break;
            case "cue":
                raw = text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                    .Select(l => { var m = Regex.Match(l, "FILE\\s+\"([^\"]+)\""); return m.Success ? m.Groups[1].Value : l[5..].Trim(); });
                break;
            case "aimppl4":
            case "aimppl":
                // #-----CONTENT-----# дальше строки "путь|название|..." ; служебные строки начинаются с # или -
                var lines = text.Split('\n').Select(l => l.Trim('\r', ' ', '﻿'));
                bool content = false;
                var list = new List<string>();
                foreach (var l in lines)
                {
                    if (l.StartsWith("#-----CONTENT")) { content = true; continue; }
                    if (l.StartsWith("#-----")) { content = false; continue; }
                    if (!content || l.Length == 0 || l.StartsWith("-") || l.StartsWith("#")) continue;
                    var p = l.Split('|')[0];
                    if (p.Length > 2) list.Add(p);
                }
                raw = list;
                break;
            default:
                raw = text.Split('\n').Select(l => l.Trim('\r', ' ', '﻿')).Where(l => l.Length > 0 && !l.StartsWith("#"));
                break;
        }
        foreach (var r in raw)
        {
            var p = Resolve(r.Trim(), dir);
            if (p != null) { if (!result.Contains(p)) result.Add(p); }
            else missing++;
        }
        return result;
    }

    static string ReadText(string file)
    {
        var bytes = File.ReadAllBytes(file);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 4 && bytes[1] == 0 && bytes[3] == 0) return Encoding.Unicode.GetString(bytes);
        var utf8 = new UTF8Encoding(false, true);
        try { return utf8.GetString(bytes).TrimStart('﻿'); }
        catch { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(1251).GetString(bytes); }
    }

    /// Путь из плейлиста: абсолютный, относительный или с другого компьютера (ищем по хвосту рядом с плейлистом)
    static string Resolve(string p, string dir)
    {
        if (p.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(p, UriKind.Absolute, out var u)) p = u.LocalPath;
        if (p.Length == 0) return null;
        try
        {
            if (Path.IsPathRooted(p) && File.Exists(p)) return p;
            var rel = Path.GetFullPath(Path.Combine(dir, p));
            if (File.Exists(rel)) return rel;
        }
        catch { }
        var parts = p.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int take = Math.Min(4, parts.Length); take >= 1; take--)
        {
            var tail = Path.Combine(parts.Skip(parts.Length - take).ToArray());
            var c = Path.Combine(dir, tail);
            if (File.Exists(c)) return c;
        }
        return null;
    }

    public static void SaveM3U(string file, IEnumerable<string> paths, Func<string, double?> duration)
    {
        var sb = new StringBuilder("#EXTM3U\r\n");
        foreach (var p in paths) sb.Append($"#EXTINF:{(int)(duration(p) ?? -1)},{Path.GetFileNameWithoutExtension(p)}\r\n{p}\r\n");
        File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
    }
}
