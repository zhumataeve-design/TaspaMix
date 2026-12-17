using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Xml.Linq;

namespace TaspaMix;

public enum SlideActionKind { Slide, Next, Previous, First, Last, LastViewed, End, Media, Effect }
public record SlideAction(SlideActionKind Kind, int Index = 0);
public enum SlideMediaKind { Audio, Video }

public class SlideMedia
{
    public string ShapeID; public SlideMediaKind Kind; public string Path; public Rect Rect;
    public double Volume = 1; public bool Loop;
}
public enum MediaCmd { Play, Stop, Toggle, Pause, Resume }
public record MediaCommand(MediaCmd Cmd, string ShapeID);
public class MediaTrigger { public string ShapeID; public List<List<MediaCommand>> Steps = new(); }
public record SlideHotspot(Rect Rect, SlideAction Action, string ShapeID = null);

/// Анимация фигуры: «Вход», «Выход» или движение по пути
public class ShapeEffect
{
    public string ShapeID; public bool Exit; public int Preset; public int Subtype; public double Duration;
    public double Delay; public Vector? Move;
}
public class EffectTrigger { public string ShapeID; public List<List<ShapeEffect>> Steps = new(); }
public record SlideGIFRef(Rect Rect, string Path, Rect? Crop);

public class PPTXSlideInfo
{
    public string File;
    public bool Hidden;
    public bool AdvanceOnClick = true;
    public List<SlideHotspot> Hotspots = new();
    public List<SlideGIFRef> Gifs = new();
    public List<SlideMedia> Media = new();
    public List<MediaCommand> Autoplay = new();
    public List<List<MediaCommand>> ClickSteps = new();
    public List<MediaTrigger> Triggers = new();
    public List<EffectTrigger> EffectTriggers = new();
    /// Фигуры с анимацией: где лежат (доли слайда, от левого верхнего угла)
    public Dictionary<string, Rect> AnimatedShapes = new();
    /// Фигуры, которые появляются по кнопке или щелчку — до этого их не видно
    public HashSet<string> InitiallyHidden = new();
    /// Покачивание: угол (градусы) и период (с)
    public Dictionary<string, (double Amplitude, double Period)> Wobble = new();
    /// Анимации «по щелчку» из основной последовательности
    public List<List<ShapeEffect>> MainSteps = new();
}

/// Разбор PPTX: кнопки, GIF, медиа, анимации. Тот же алгоритм, что в Mac-версии (PPTX.swift)
public static class PPTXParser
{
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly HashSet<string> ShapeNames = new() { "sp", "pic", "cxnSp", "graphicFrame", "grpSp" };

    static IEnumerable<XElement> D(XElement e, string local) => e.Descendants().Where(x => x.Name.LocalName == local);
    static XElement Child(XElement e, string local) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == local);
    static IEnumerable<XElement> Kids(XElement e) => e?.Elements() ?? Enumerable.Empty<XElement>();
    static string A(XElement e, string name) => e?.Attribute(name)?.Value;
    static string Rid(XElement e, string local) => e?.Attribute(R + local)?.Value;

    static XElement ShapeOwner(XElement node)
    {
        var cur = node.Parent;
        while (cur != null) { if (ShapeNames.Contains(cur.Name.LocalName)) return cur; cur = cur.Parent; }
        return null;
    }

    static XElement Xfrm(XElement shape) => shape.Name.LocalName switch
    {
        "grpSp" => Child(Child(shape, "grpSpPr"), "xfrm"),
        "graphicFrame" => Child(shape, "xfrm"),
        _ => Child(Child(shape, "spPr"), "xfrm")
    };

    static (double, double)? Pair(XElement e, string a, string b) =>
        e != null && double.TryParse(A(e, a), out var x) && double.TryParse(A(e, b), out var y) ? (x, y) : null;

    /// Положение фигуры в EMU с учётом групп
    static Rect? AbsoluteRect(XElement shape)
    {
        var x = Xfrm(shape);
        if (x == null) return null;
        var off = Pair(Child(x, "off"), "x", "y");
        var ext = Pair(Child(x, "ext"), "cx", "cy");
        if (off == null || ext == null) return null;
        var r = new Rect(off.Value.Item1, off.Value.Item2, ext.Value.Item1, ext.Value.Item2);
        var p = shape.Parent;
        while (p != null)
        {
            if (p.Name.LocalName == "grpSp" && Xfrm(p) is XElement gx)
            {
                var go = Pair(Child(gx, "off"), "x", "y"); var ge = Pair(Child(gx, "ext"), "cx", "cy");
                var co = Pair(Child(gx, "chOff"), "x", "y"); var ce = Pair(Child(gx, "chExt"), "cx", "cy");
                if (go != null && ge != null && co != null && ce != null && ce.Value.Item1 > 0 && ce.Value.Item2 > 0)
                {
                    double sx = ge.Value.Item1 / ce.Value.Item1, sy = ge.Value.Item2 / ce.Value.Item2;
                    r = new Rect(go.Value.Item1 + (r.X - co.Value.Item1) * sx, go.Value.Item2 + (r.Y - co.Value.Item2) * sy, r.Width * sx, r.Height * sy);
                }
            }
            p = p.Parent;
        }
        return r;
    }

    static Dictionary<string, string> Rels(ZipArchive z, string path)
    {
        var d = new Dictionary<string, string>();
        var e = z.GetEntry(path);
        if (e == null) return d;
        using var s = e.Open();
        foreach (var r in XDocument.Load(s).Descendants().Where(x => x.Name.LocalName == "Relationship"))
            if (A(r, "Id") is string id && A(r, "Target") is string t) d[id] = t;
        return d;
    }

    static XDocument Load(ZipArchive z, string path)
    {
        var e = z.GetEntry(path);
        if (e == null) return null;
        using var s = e.Open();
        return XDocument.Load(s);
    }

    /// Разобрать презентацию; медиа и GIF извлекаются в workDir
    public static List<PPTXSlideInfo> Parse(string pptx, string workDir)
    {
        try
        {
            using var z = ZipFile.OpenRead(pptx);
            var pres = Load(z, "ppt/presentation.xml");
            if (pres == null) return null;
            var presRels = Rels(z, "ppt/_rels/presentation.xml.rels");
            double cx = 12192000, cy = 6858000;
            if (D(pres.Root, "sldSz").FirstOrDefault() is XElement sz)
            {
                if (double.TryParse(A(sz, "cx"), out var a)) cx = a;
                if (double.TryParse(A(sz, "cy"), out var b)) cy = b;
            }
            var files = D(pres.Root, "sldId").Select(e => Rid(e, "id")).Where(id => id != null && presRels.ContainsKey(id))
                .Select(id => Path.GetFileName(presRels[id])).ToList();
            if (files.Count == 0) return null;
            var indexOf = new Dictionary<string, int>();
            for (int i = 0; i < files.Count; i++) indexOf.TryAdd(files[i], i);
            Directory.CreateDirectory(workDir);
            Rect Norm(Rect r) => new(r.X / cx, r.Y / cy, r.Width / cx, r.Height / cy);

            string Extract(string target)
            {
                // target относительно ppt/slides/
                if (target.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) { try { var p = new Uri(target).LocalPath; return File.Exists(p) ? p : null; } catch { return null; } }
                var full = Path.GetFullPath(Path.Combine("/ppt/slides", target)).Replace('\\', '/');
                var entryPath = full[(full.IndexOf("ppt/", StringComparison.Ordinal))..];
                var entry = z.GetEntry(entryPath);
                if (entry == null) return null;
                var dst = Path.Combine(workDir, entryPath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(dst) || new FileInfo(dst).Length != entry.Length)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    entry.ExtractToFile(dst, true);
                }
                return dst;
            }

            var result = new List<PPTXSlideInfo>();
            foreach (var file in files)
            {
                var info = new PPTXSlideInfo { File = file };
                result.Add(info);
                var doc = Load(z, "ppt/slides/" + file);
                if (doc?.Root == null) continue;
                info.Hidden = A(doc.Root, "show") == "0";
                if (D(doc.Root, "transition").FirstOrDefault() is XElement tr && A(tr, "advClick") == "0") info.AdvanceOnClick = false;
                var slideRels = Rels(z, "ppt/slides/_rels/" + file + ".rels");

                // Кнопки
                foreach (var link in D(doc.Root, "hlinkClick"))
                {
                    var owner = ShapeOwner(link);
                    if (owner == null || AbsoluteRect(owner) is not Rect r) continue;
                    var act = A(link, "action") ?? "";
                    var rid = Rid(link, "id") ?? "";
                    SlideAction action = null;
                    if (act.Contains("hlinksldjump") && slideRels.TryGetValue(rid, out var t) && indexOf.TryGetValue(Path.GetFileName(t), out var idx)) action = new(SlideActionKind.Slide, idx);
                    else if (act.Contains("hlinkshowjump"))
                    {
                        if (act.Contains("nextslide")) action = new(SlideActionKind.Next);
                        else if (act.Contains("previousslide")) action = new(SlideActionKind.Previous);
                        else if (act.Contains("firstslide")) action = new(SlideActionKind.First);
                        else if (act.Contains("lastslideviewed")) action = new(SlideActionKind.LastViewed);
                        else if (act.Contains("lastslide")) action = new(SlideActionKind.Last);
                        else if (act.Contains("endshow")) action = new(SlideActionKind.End);
                    }
                    if (action == null) continue;
                    var sid = A(D(owner, "cNvPr").FirstOrDefault(), "id");
                    info.Hotspots.Add(new SlideHotspot(Norm(r), action, sid));
                }

                // GIF
                foreach (var pic in D(doc.Root, "pic"))
                {
                    var blip = D(pic, "blip").FirstOrDefault();
                    var rid = Rid(blip, "embed");
                    if (rid == null || !slideRels.TryGetValue(rid, out var target) || !target.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) continue;
                    if (AbsoluteRect(pic) is not Rect r) continue;
                    var path = Extract(target);
                    if (path == null) continue;
                    Rect? crop = null;
                    if (D(pic, "srcRect").FirstOrDefault() is XElement src)
                    {
                        double V(string k) => (double.TryParse(A(src, k), out var v) ? v : 0) / 100000;
                        double l = V("l"), tt = V("t"), rr = V("r"), b = V("b");
                        if (l != 0 || tt != 0 || rr != 0 || b != 0) crop = new Rect(l, tt, Math.Max(0.01, 1 - l - rr), Math.Max(0.01, 1 - tt - b));
                    }
                    info.Gifs.Add(new SlideGIFRef(Norm(r), path, crop));
                }

                ParseMedia(doc, slideRels, Extract, Norm, info);
                ParseEffects(doc, Norm, info);
            }
            return result;
        }
        catch { return null; }
    }

    static void ParseMedia(XDocument doc, Dictionary<string, string> rels, Func<string, string> extract, Func<Rect, Rect> norm, PPTXSlideInfo info)
    {
        string FilePath(string rid) => rid != null && rels.TryGetValue(rid, out var t) ? extract(t) : null;
        foreach (var pic in D(doc.Root, "pic"))
        {
            var audio = D(pic, "audioFile").FirstOrDefault();
            var video = D(pic, "videoFile").FirstOrDefault();
            if (audio == null && video == null) continue;
            var id = A(D(pic, "cNvPr").FirstOrDefault(), "id");
            if (id == null) continue;
            var embed = Rid(D(pic, "media").FirstOrDefault(), "embed");
            var link = Rid(video ?? audio, "link");
            var path = FilePath(embed) ?? FilePath(link);
            if (path == null) continue;
            info.Media.Add(new SlideMedia { ShapeID = id, Kind = video != null ? SlideMediaKind.Video : SlideMediaKind.Audio, Path = path, Rect = AbsoluteRect(pic) is Rect r ? norm(r) : Rect.Empty });
        }
        var timing = D(doc.Root, "timing").FirstOrDefault();
        if (info.Media.Count == 0 || timing == null) return;
        var ids = info.Media.Select(m => m.ShapeID).ToHashSet();
        foreach (var node in D(timing, "cMediaNode"))
        {
            var spid = A(D(node, "spTgt").FirstOrDefault(), "spid");
            var m = info.Media.FirstOrDefault(x => x.ShapeID == spid);
            if (m == null) continue;
            if (double.TryParse(A(node, "vol"), out var v)) m.Volume = v / 100000;
            if (A(Child(node, "cTn"), "repeatCount") == "indefinite") m.Loop = true;
        }
        var triggerSteps = new Dictionary<string, SortedDictionary<int, List<MediaCommand>>>();
        var mainSteps = new SortedDictionary<int, List<MediaCommand>>();
        foreach (var cmdEl in D(timing, "cmd"))
        {
            var spid = A(D(cmdEl, "spTgt").FirstOrDefault(), "spid");
            if (spid == null || !ids.Contains(spid)) continue;
            var c = A(cmdEl, "cmd") ?? "";
            MediaCmd? kind = c.StartsWith("playFrom") || c == "play" ? MediaCmd.Play : c == "stop" ? MediaCmd.Stop : c == "togglePause" ? MediaCmd.Toggle : c == "pause" ? MediaCmd.Pause : c == "resume" ? MediaCmd.Resume : null;
            if (kind == null) continue;
            var command = new MediaCommand(kind.Value, spid);
            XElement cur = cmdEl, stepPar = null;
            while (cur != null)
            {
                var type = A(cur, "nodeType");
                if (cur.Name.LocalName == "cTn" && (type == "interactiveSeq" || type == "mainSeq"))
                {
                    var pars = Kids(Child(cur, "childTnLst")).Where(x => x.Name.LocalName == "par").ToList();
                    int idx = stepPar != null ? Math.Max(0, pars.IndexOf(stepPar)) : 0;
                    if (type == "interactiveSeq")
                    {
                        var trig = A(D(Child(cur, "stCondLst") ?? cur, "spTgt").FirstOrDefault(), "spid");
                        if (trig != null)
                        {
                            if (!triggerSteps.TryGetValue(trig, out var dict)) triggerSteps[trig] = dict = new();
                            if (!dict.TryGetValue(idx, out var l)) dict[idx] = l = new();
                            l.Add(command);
                        }
                    }
                    else
                    {
                        bool withSlide = stepPar != null && D(Child(Child(stepPar, "cTn") ?? stepPar, "stCondLst") ?? stepPar, "cond").Any(x => A(x, "evt") == "onBegin");
                        if (withSlide) info.Autoplay.Add(command);
                        else { if (!mainSteps.TryGetValue(idx, out var l)) mainSteps[idx] = l = new(); l.Add(command); }
                    }
                    break;
                }
                if (cur.Name.LocalName == "par" && cur.Parent?.Name.LocalName == "childTnLst" && cur.Parent.Parent is XElement owner && owner.Name.LocalName == "cTn"
                    && A(owner, "nodeType") is "interactiveSeq" or "mainSeq") stepPar = cur;
                cur = cur.Parent;
            }
        }
        info.ClickSteps = mainSteps.Values.ToList();
        foreach (var (trig, steps) in triggerSteps)
        {
            info.Triggers.Add(new MediaTrigger { ShapeID = trig, Steps = steps.Values.ToList() });
            var cnv = D(doc.Root, "cNvPr").FirstOrDefault(x => A(x, "id") == trig);
            if (cnv != null && ShapeOwner(cnv) is XElement own && AbsoluteRect(own) is Rect r)
                info.Hotspots.Add(new SlideHotspot(norm(r), new SlideAction(SlideActionKind.Media, info.Triggers.Count - 1)));
        }
    }

    static double MaxDur(XElement ctn) => D(ctn, "cTn").Select(c => double.TryParse(A(c, "dur"), out var d) ? d : -1).Where(d => d >= 0).DefaultIfEmpty(500).Max();

    static Vector? PathEnd(string path)
    {
        var nums = (path ?? "").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? (double?)v : null).Where(v => v != null).Select(v => v.Value).ToList();
        if (nums.Count < 2) return null;
        var v = new Vector(nums[^2], nums[^1]);
        return Math.Abs(v.X) < 0.0001 && Math.Abs(v.Y) < 0.0001 ? null : v;
    }

    static void ParseEffects(XDocument doc, Func<Rect, Rect> norm, PPTXSlideInfo info)
    {
        var timing = D(doc.Root, "timing").FirstOrDefault();
        if (timing == null) return;
        XElement Shape(string id) { var cnv = D(doc.Root, "cNvPr").FirstOrDefault(x => A(x, "id") == id); return cnv == null ? null : ShapeOwner(cnv); }
        void Track(string id) { if (!info.AnimatedShapes.ContainsKey(id) && Shape(id) is XElement s && AbsoluteRect(s) is Rect r) info.AnimatedShapes[id] = norm(r); }

        // Бесконечное покачивание
        foreach (var ctn in D(timing, "cTn").Where(c => A(c, "presetClass") == "emph" && A(c, "repeatCount") == "indefinite"))
        {
            var rots = D(ctn, "animRot").ToList();
            var target = A(D(ctn, "spTgt").FirstOrDefault(), "spid");
            if (rots.Count == 0 || target == null || Shape(target) == null) continue;
            double maxBy = rots.Select(r => double.TryParse(A(r, "by"), out var v) ? Math.Abs(v) : 0).DefaultIfEmpty(120000).Max();
            double end = 0;
            foreach (var c in D(ctn, "cTn"))
            {
                double dur = double.TryParse(A(c, "dur"), out var d) ? d : 0;
                double delay = D(Child(c, "stCondLst") ?? c, "cond").Select(x => double.TryParse(A(x, "delay"), out var v) ? v : 0).DefaultIfEmpty(0).Max();
                end = Math.Max(end, delay + dur);
            }
            double amp = Math.Min(15, Math.Max(1, maxBy / 60000 / (rots.Count > 1 ? 2 : 1)));
            info.Wobble[target] = (amp, Math.Max(0.2, Math.Min(4, end / 1000)));
            Track(target);
        }

        // Основная последовательность: щелчки
        var mainSeq = D(timing, "cTn").FirstOrDefault(c => A(c, "nodeType") == "mainSeq");
        if (mainSeq != null)
        {
            var firstSeen = new Dictionary<string, bool>();
            foreach (var group in Kids(Child(mainSeq, "childTnLst")).Where(x => x.Name.LocalName == "par"))
            {
                var effects = new List<ShapeEffect>();
                double cursor = 0, lastStart = 0;
                bool needsClick = false;
                foreach (var ctn in D(group, "cTn"))
                {
                    var cls = A(ctn, "presetClass");
                    var target = A(D(ctn, "spTgt").FirstOrDefault(), "spid");
                    if (cls == null || target == null) continue;
                    var node = A(ctn, "nodeType") ?? "";
                    if (node == "clickEffect") needsClick = true;
                    double dur = Math.Max(0.15, Math.Min(4, MaxDur(ctn) / 1000));
                    double own = D(Child(ctn, "stCondLst") ?? new XElement("x"), "cond").Select(x => double.TryParse(A(x, "delay"), out var v) ? v : 0).DefaultIfEmpty(0).Max();
                    double start = (node == "withEffect" ? lastStart : node == "afterEffect" ? cursor : 0) + own / 1000;
                    lastStart = start;
                    if (A(ctn, "repeatCount") != "indefinite") cursor = Math.Max(cursor, start + dur);
                    int preset = int.TryParse(A(ctn, "presetID"), out var p) ? p : 10;
                    int sub = int.TryParse(A(ctn, "presetSubtype"), out var s) ? s : 0;
                    if (cls is "entr" or "exit") effects.Add(new ShapeEffect { ShapeID = target, Exit = cls == "exit", Preset = preset, Subtype = sub, Duration = dur, Delay = start });
                    else if (cls == "path" && PathEnd(A(D(ctn, "animMotion").FirstOrDefault(), "path")) is Vector v)
                        effects.Add(new ShapeEffect { ShapeID = target, Duration = dur, Delay = start, Move = v });
                }
                if (!needsClick || effects.Count == 0) continue;
                foreach (var e in effects.Where(e => e.Move == null)) firstSeen.TryAdd(e.ShapeID, e.Exit);
                foreach (var e in effects) Track(e.ShapeID);
                info.MainSteps.Add(effects);
            }
            foreach (var (id, exitFirst) in firstSeen) if (!exitFirst) info.InitiallyHidden.Add(id);
        }

        // Анимации по кнопке-триггеру
        foreach (var seq in D(timing, "cTn").Where(c => A(c, "nodeType") == "interactiveSeq"))
        {
            var trig = A(D(Child(seq, "stCondLst") ?? seq, "spTgt").FirstOrDefault(), "spid");
            var list = Child(seq, "childTnLst");
            if (trig == null || list == null) continue;
            var steps = new List<List<ShapeEffect>>();
            foreach (var step in Kids(list).Where(x => x.Name.LocalName == "par"))
            {
                var effects = new List<ShapeEffect>();
                foreach (var ctn in D(step, "cTn"))
                {
                    var cls = A(ctn, "presetClass");
                    var target = A(D(ctn, "spTgt").FirstOrDefault(), "spid");
                    if (cls is not ("exit" or "entr") || target == null) continue;
                    effects.Add(new ShapeEffect
                    {
                        ShapeID = target, Exit = cls == "exit",
                        Preset = int.TryParse(A(ctn, "presetID"), out var p) ? p : 10,
                        Subtype = int.TryParse(A(ctn, "presetSubtype"), out var s) ? s : 0,
                        Duration = Math.Max(0.15, Math.Min(3, MaxDur(ctn) / 1000))
                    });
                }
                if (effects.Count > 0) steps.Add(effects);
            }
            if (steps.Count == 0) continue;
            var firstSeen = new Dictionary<string, bool>();
            foreach (var e in steps.SelectMany(x => x)) firstSeen.TryAdd(e.ShapeID, e.Exit);
            foreach (var e in steps.SelectMany(x => x)) Track(e.ShapeID);
            foreach (var (id, exitFirst) in firstSeen) if (!exitFirst) info.InitiallyHidden.Add(id);
            info.EffectTriggers.Add(new EffectTrigger { ShapeID = trig, Steps = steps });
            if (Shape(trig) is XElement own && AbsoluteRect(own) is Rect r)
                info.Hotspots.Add(new SlideHotspot(norm(r), new SlideAction(SlideActionKind.Effect, info.EffectTriggers.Count - 1), trig));
        }
    }

    // MARK: Копии для вырезания фигур

    /// Копия презентации, где на слайдах убраны фигуры: keep(слайд) → какую фигуру оставить (null — убрать все анимированные).
    /// onlySlides — оставить в показе только эти слайды (null — все). Возвращает индексы оставленных слайдов по порядку страниц.
    public static List<int> MakeCopy(string pptx, List<PPTXSlideInfo> slides, string output, Func<int, string> keep, HashSet<int> onlySlides)
    {
        try
        {
            File.Copy(pptx, output, true);
            using var z = ZipFile.Open(output, ZipArchiveMode.Update);
            for (int i = 0; i < slides.Count; i++)
            {
                var s = slides[i];
                if (s.AnimatedShapes.Count == 0 || (onlySlides != null && !onlySlides.Contains(i))) continue;
                var path = "ppt/slides/" + s.File;
                var doc = Load(z, path);
                if (doc == null) continue;
                var keepId = keep(i);
                foreach (var id in s.AnimatedShapes.Keys)
                {
                    if (id == keepId) continue;
                    var cnv = D(doc.Root, "cNvPr").FirstOrDefault(x => A(x, "id") == id);
                    ShapeOwner(cnv ?? new XElement("x"))?.Remove();
                }
                z.GetEntry(path)?.Delete();
                var entry = z.CreateEntry(path, CompressionLevel.Fastest);
                using (var st = entry.Open()) doc.Save(st, SaveOptions.DisableFormatting);
            }
            if (onlySlides != null)
            {
                var pres = Load(z, "ppt/presentation.xml");
                var prels = Rels(z, "ppt/_rels/presentation.xml.rels");
                var keepFiles = onlySlides.Select(i => slides[i].File).ToHashSet();
                foreach (var e in D(pres.Root, "sldId").ToList())
                {
                    var rid = Rid(e, "id");
                    var f = rid != null && prels.TryGetValue(rid, out var t) ? Path.GetFileName(t) : "";
                    if (!keepFiles.Contains(f)) e.Remove();
                }
                z.GetEntry("ppt/presentation.xml")?.Delete();
                var pe = z.CreateEntry("ppt/presentation.xml", CompressionLevel.Fastest);
                using var ps = pe.Open();
                pres.Save(ps, SaveOptions.DisableFormatting);
                return Enumerable.Range(0, slides.Count).Where(onlySlides.Contains).ToList();
            }
            return Enumerable.Range(0, slides.Count).ToList();
        }
        catch { return null; }
    }
}
