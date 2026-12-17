using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using static TaspaMix.Loc;

namespace TaspaMix;

/// Встроенный показ презентаций: PPTX → PDF (LibreOffice) → картинки (Windows.Data.Pdf), кнопки, GIF, медиа, анимации
public sealed class SlideShow
{
    readonly AppModel model;
    VideoController Video => model.Video;
    public bool Active { get; private set; }
    public bool Preparing { get; private set; }
    public string Name { get; private set; }
    public string Status { get; private set; } = "";
    public int Index { get; private set; }
    public int Count => pages?.Count ?? 0;
    public BitmapSource CurrentThumb, NextThumb;
    public event Action Changed;

    List<PPTXSlideInfo> slides = new();
    List<string> pages;                       // PNG-файлы страниц
    List<string> cleanPages;
    readonly List<(Dictionary<int, string> Page, Dictionary<int, string> Shape)> soloLayers = new();
    readonly List<int> history = new();
    string currentPath, outDir;
    readonly Dictionary<int, HashSet<string>> hiddenShapes = new();
    readonly Dictionary<int, Dictionary<string, Vector>> movedShapes = new();
    readonly Dictionary<int, int> effectPos = new(), triggerPos = new();
    int mainPos;
    List<List<MediaCommand>> pendingClicks = new();
    readonly Dictionary<string, MediaElement> players = new();
    readonly Dictionary<string, (Image Patch, Image Sprite, Rect Rect, ShapeOverlayInfo Info)> shapes = new();

    public sealed class ShapeOverlayInfo { public Rect Rect; public Vector Offset; public bool Hidden; public (double Amplitude, double Period)? Wobble; }

    public SlideShow(AppModel model) { this.model = model; }

    // MARK: LibreOffice

    public static string SofficePath
    {
        get
        {
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                var p = Path.Combine(root, "LibreOffice", "program", "soffice.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }
    }

    static string CacheRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "taspaMIX", "slides");

    static string CacheKey(string path)
    {
        var fi = new FileInfo(path);
        var raw = $"w4|{path}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16].ToLowerInvariant();
    }

    static string ConvertToPdf(string soffice, string file, string outDir)
    {
        try
        {
            var profile = new Uri(Path.Combine(CacheRoot, "lo-profile")).AbsoluteUri;
            var filter = "pdf:impress_pdf_Export:{\"ExportHiddenSlides\":{\"type\":\"boolean\",\"value\":\"true\"}}";
            var psi = new ProcessStartInfo(soffice, $"\"-env:UserInstallation={profile}\" --headless --norestore --convert-to \"{filter.Replace("\"", "\\\"")}\" --outdir \"{outDir}\" \"{file}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            using var p = Process.Start(psi);
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(180000);
            return err;
        }
        catch (Exception e) { return e.Message; }
    }

    /// PDF → PNG-страницы (ширина 1920)
    static async Task<List<string>> RenderPdf(string pdf, string dir, string prefix)
    {
        var list = new List<string>();
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(pdf);
        var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        for (uint i = 0; i < doc.PageCount; i++)
        {
            var png = Path.Combine(dir, $"{prefix}{i:000}.png");
            if (!File.Exists(png))
            {
                using var page = doc.GetPage(i);
                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 1920 });
                stream.Seek(0);
                using var fs = File.Create(png);
                await stream.AsStreamForRead().CopyToAsync(fs);
            }
            list.Add(png);
        }
        return list;
    }

    // MARK: Открытие

    public void Open(string path)
    {
        Stop();
        Name = Path.GetFileNameWithoutExtension(path);
        currentPath = path;
        slides = new(); pages = null; cleanPages = null; soloLayers.Clear();
        hiddenShapes.Clear(); movedShapes.Clear(); history.Clear();
        bool isPdf = Formats.Ext(path) == "pdf";
        bool isPptx = Formats.Ext(path) is "pptx" or "ppsx" or "pptm";
        outDir = Path.Combine(CacheRoot, CacheKey(path));
        Directory.CreateDirectory(outDir);
        var pdf = isPdf ? path : Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + ".pdf");
        bool cached = File.Exists(pdf);
        var soffice = SofficePath;
        if (!cached && soffice == null)
        {
            SetStatus(L("Для PPTX нужен LibreOffice (бесплатно, libreoffice.org) — или сохрани презентацию как PDF"));
            return;
        }
        Preparing = true;
        SetStatus(cached ? L("Открываю «{0}»…", Name) : L("Готовлю слайды «{0}»… (первый раз 5–30 секунд)", Name));
        var opening = path;
        Task.Run(async () =>
        {
            string message = "";
            if (!cached) message = ConvertToPdf(soffice, path, outDir);
            List<PPTXSlideInfo> info = isPptx ? PPTXParser.Parse(path, Path.Combine(outDir, "pptx")) : null;
            List<string> pg = null;
            try { if (File.Exists(pdf)) pg = await RenderPdf(pdf, outDir, "p"); } catch (Exception e) { message = e.Message; }
            Application.Current.Dispatcher.Invoke(() =>
            {
                if (currentPath != opening) return;
                Preparing = false;
                if (pg == null || pg.Count == 0) { SetStatus(L("Не удалось подготовить слайды. {0}", message.Length > 120 ? message[..120] : message)); return; }
                slides = info ?? new();
                pages = pg;
                Active = true;
                Video.OnSlideClick = Click;
                Video.SlideHitTest = p => Hotspots(p).Any();
                Show(Enumerable.Range(0, Math.Max(slides.Count, pages.Count)).FirstOrDefault(i => i >= slides.Count || !slides[i].Hidden), remember: false);
                if (info != null && info.Any(s => s.AnimatedShapes.Count > 0) && soffice != null) PrepareClean(path, info, soffice);
            });
        });
    }

    /// Копия без анимированных фигур и «слои» перекрывающихся фигур — чтобы вырезать каждую фигуру чисто
    void PrepareClean(string pptx, List<PPTXSlideInfo> info, string soffice)
    {
        var opening = pptx;
        var dir = Path.Combine(outDir, "clean");
        Directory.CreateDirectory(dir);
        Task.Run(async () =>
        {
            try
            {
                var cleanPdf = Path.Combine(dir, "clean.pdf");
                if (!File.Exists(cleanPdf))
                {
                    var copy = Path.Combine(dir, "clean.pptx");
                    if (PPTXParser.MakeCopy(pptx, info, copy, _ => null, null) != null) { ConvertToPdf(soffice, copy, dir); File.Delete(copy); }
                }
                var cp = File.Exists(cleanPdf) ? await RenderPdf(cleanPdf, dir, "c") : null;
                Application.Current.Dispatcher.Invoke(() =>
                {
                    if (currentPath != opening || cp == null || cp.Count != pages.Count) return;
                    cleanPages = cp;
                    if (Active) RefreshShapes();
                });
                // слои перекрывающихся фигур
                var layers = new List<Dictionary<int, string>>();
                for (int si = 0; si < info.Count; si++)
                {
                    var s = info[si];
                    if (s.AnimatedShapes.Count < 2) continue;
                    var ids = s.AnimatedShapes.Keys.OrderBy(k => int.TryParse(k, out var n) ? n : 0).ToList();
                    var over = ids.Where(a => ids.Any(b =>
                    {
                        if (b == a) return false;
                        var ra = s.AnimatedShapes[a]; var rb = s.AnimatedShapes[b]; var x = Rect.Intersect(ra, rb);
                        return !x.IsEmpty && x.Width * x.Height > 0.05 * Math.Min(ra.Width * ra.Height, rb.Width * rb.Height);
                    })).Take(16).ToList();
                    for (int k = 0; k < over.Count; k++) { while (layers.Count <= k) layers.Add(new()); layers[k][si] = over[k]; }
                }
                var ready = new List<(Dictionary<int, string>, Dictionary<int, string>)>();
                for (int k = 0; k < layers.Count; k++)
                {
                    var keep = layers[k];
                    var pdfK = Path.Combine(dir, $"solo{k}.pdf");
                    var mapK = Path.Combine(dir, $"solo{k}.json");
                    if (!File.Exists(pdfK))
                    {
                        var copy = Path.Combine(dir, $"solo{k}.pptx");
                        var kept = PPTXParser.MakeCopy(pptx, info, copy, i => keep.TryGetValue(i, out var id) ? id : null, keep.Keys.ToHashSet());
                        if (kept == null) continue;
                        ConvertToPdf(soffice, copy, dir);
                        File.Delete(copy);
                        File.WriteAllText(mapK, JsonSerializer.Serialize(kept));
                    }
                    if (!File.Exists(pdfK) || !File.Exists(mapK)) continue;
                    var keptIdx = JsonSerializer.Deserialize<List<int>>(File.ReadAllText(mapK));
                    var pngs = await RenderPdf(pdfK, dir, $"s{k}_");
                    if (pngs.Count != keptIdx.Count) continue;
                    var pageMap = new Dictionary<int, string>();
                    for (int p = 0; p < keptIdx.Count; p++) pageMap[keptIdx[p]] = pngs[p];
                    ready.Add((pageMap, keep));
                }
                if (ready.Count > 0)
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        if (currentPath != opening) return;
                        soloLayers.Clear(); soloLayers.AddRange(ready);
                        if (Active) RefreshShapes();
                    });
            }
            catch { }
        });
    }

    void SetStatus(string s) { Status = s; model.SetStatus(s); Changed?.Invoke(); }

    // MARK: Картинки

    readonly Dictionary<string, BitmapSource> imgCache = new();
    BitmapSource Img(string png)
    {
        if (png == null) return null;
        if (imgCache.TryGetValue(png, out var b)) return b;
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(png); bi.EndInit(); bi.Freeze();
            if (imgCache.Count > 40) imgCache.Clear();
            imgCache[png] = bi;
            return bi;
        }
        catch { return null; }
    }
    BitmapSource Render(int i) => pages != null && i >= 0 && i < pages.Count ? Img(pages[i]) : null;
    BitmapSource RenderClean(int i) => cleanPages != null && i >= 0 && i < cleanPages.Count ? Img(cleanPages[i]) : null;
    BitmapSource RenderSolo(int i, string id) => soloLayers.FirstOrDefault(l => l.Shape.TryGetValue(i, out var s) && s == id) is var l && l.Page != null && l.Page.TryGetValue(i, out var p) ? Img(p) : null;
    PPTXSlideInfo Info(int i) => i >= 0 && i < slides.Count ? slides[i] : null;

    // MARK: Показ слайда

    void Show(int i, bool remember = true)
    {
        var img = Render(i);
        if (img == null) return;
        if (remember && i != Index) history.Add(Index);
        Index = i;
        TeardownMedia();
        Video.SlideCanvas.Children.Clear();
        shapes.Clear();
        Video.ShowSlide(img);
        CurrentThumb = img;
        NextThumb = NextVisible(i) is int n ? Render(n) : null;
        effectPos.Clear(); triggerPos.Clear();
        mainPos = 0;
        var info = Info(i);
        if (info != null && info.MainSteps.Count > 0)
        {
            var ids = info.MainSteps.SelectMany(s => s).Select(e => e.ShapeID).ToHashSet();
            var h = hiddenShapes.TryGetValue(i, out var hs) ? hs : new HashSet<string>(info.InitiallyHidden);
            h.ExceptWith(ids); h.UnionWith(info.InitiallyHidden.Intersect(ids));
            hiddenShapes[i] = h;
            movedShapes[i] = new();
        }
        RefreshShapes();
        SetupMedia(i);
        LoadGifs(i);
        UpdateStatus();
    }

    void UpdateStatus()
    {
        int links = Info(Index)?.Hotspots.Count ?? 0;
        Status = L("Слайд {0} из {1}", Index + 1, Count) + (links > 0 ? L(" • кнопок: {0} — кликай прямо по слайду", links) : "");
        Changed?.Invoke();
    }

    int? NextVisible(int i) { for (int j = i + 1; j < Count; j++) if (Info(j)?.Hidden != true) return j; return null; }
    int? PrevVisible(int i) { for (int j = i - 1; j >= 0; j--) if (Info(j)?.Hidden != true) return j; return null; }

    public void Next()
    {
        if (!Active) return;
        var info = Info(Index);
        if (info != null && mainPos < info.MainSteps.Count) { FireMainStep(); return; }
        if (pendingClicks.Count > 0) { var c = pendingClicks[0]; pendingClicks.RemoveAt(0); Run(c); return; }
        if (NextVisible(Index) is int n) Show(n);
    }
    public void Previous() { if (Active && PrevVisible(Index) is int p) Show(p); }
    /// В начало: игра с нуля, все спрятанные фигуры возвращаются
    public void First() { if (!Active) return; hiddenShapes.Clear(); movedShapes.Clear(); Show(Enumerable.Range(0, Count).FirstOrDefault(i => Info(i)?.Hidden != true)); }
    public void Back() { if (!Active) return; if (history.Count == 0) { Previous(); return; } var l = history[^1]; history.RemoveAt(history.Count - 1); Show(l, remember: false); }

    public void Stop()
    {
        if (!Active && !Preparing) return;
        Active = false;
        TeardownMedia();
        if (Video != null) { Video.OnSlideClick = null; Video.SlideHitTest = null; Video.HideSlide(); }
        CurrentThumb = NextThumb = null;
        if (Name != null) Status = L("Показ слайдов завершён");
        Changed?.Invoke();
    }

    // MARK: Кнопки

    List<SlideHotspot> Hotspots(Point p)
    {
        var info = Info(Index);
        if (!Active || info == null) return new();
        var hidden = hiddenShapes.TryGetValue(Index, out var h) ? h : info.InitiallyHidden;
        return info.Hotspots.AsEnumerable().Reverse().Where(s => s.Rect.Contains(p) && !(s.ShapeID != null && hidden.Contains(s.ShapeID))).ToList();
    }

    public void Click(Point p)
    {
        if (!Active) return;
        var hits = Hotspots(p);
        var effect = hits.FirstOrDefault(h => h.Action.Kind == SlideActionKind.Effect);
        var link = hits.FirstOrDefault(h => h.Action.Kind != SlideActionKind.Effect && !(h.Action.Kind == SlideActionKind.Slide && h.Action.Index == Index));
        if (effect != null)
        {
            double wait = FireEffect(effect.Action.Index);
            if (link != null)
            {
                int from = Index;
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Min(0.8, wait + 0.05)) };
                t.Tick += (_, _) => { t.Stop(); if (Active && Index == from) Perform(link.Action); };
                t.Start();
            }
        }
        else if (link != null) Perform(link.Action);
        else if (Info(Index)?.AdvanceOnClick != false) Next();
    }

    void Perform(SlideAction a)
    {
        switch (a.Kind)
        {
            case SlideActionKind.Slide: Show(a.Index); break;
            case SlideActionKind.Next: Next(); break;
            case SlideActionKind.Previous: Previous(); break;
            case SlideActionKind.First: Show(Enumerable.Range(0, Count).FirstOrDefault(i => Info(i)?.Hidden != true)); break;
            case SlideActionKind.Last: Show(Enumerable.Range(0, Count).LastOrDefault(i => Info(i)?.Hidden != true)); break;
            case SlideActionKind.LastViewed: Back(); break;
            case SlideActionKind.End: Stop(); break;
            case SlideActionKind.Media: FireTrigger(a.Index); break;
            case SlideActionKind.Effect: FireEffect(a.Index); break;
        }
    }

    // MARK: Звук и видео на слайде

    void TeardownMedia()
    {
        foreach (var p in players.Values) { try { p.Stop(); p.Close(); } catch { } Video?.SlideCanvas.Children.Remove(p); }
        players.Clear();
        pendingClicks = new();
    }

    void SetupMedia(int i)
    {
        var info = Info(i);
        if (info == null || info.Media.Count == 0) return;
        var c = Video.SlideCanvas;
        foreach (var m in info.Media)
        {
            var me = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Source = new Uri(m.Path), Volume = m.Volume, Stretch = Stretch.Uniform, IsHitTestVisible = false };
            var loop = m.Loop;
            me.MediaEnded += (_, _) => { if (loop) { me.Position = TimeSpan.Zero; me.Play(); } };
            if (m.Kind == SlideMediaKind.Video && !m.Rect.IsEmpty)
            {
                me.Width = m.Rect.Width * c.Width; me.Height = m.Rect.Height * c.Height;
                Canvas.SetLeft(me, m.Rect.X * c.Width); Canvas.SetTop(me, m.Rect.Y * c.Height);
            }
            else { me.Width = 1; me.Height = 1; }
            c.Children.Add(me);
            me.Play(); me.Pause();   // открыть, первый кадр
            players[m.ShapeID] = me;
        }
        pendingClicks = info.ClickSteps.Select(s => s.ToList()).ToList();
        Run(info.Autoplay);
    }

    void Run(IEnumerable<MediaCommand> cmds)
    {
        bool started = false;
        foreach (var c in cmds)
        {
            if (!players.TryGetValue(c.ShapeID, out var p)) continue;
            switch (c.Cmd)
            {
                case MediaCmd.Play: p.Position = TimeSpan.Zero; p.Play(); started = true; break;
                case MediaCmd.Stop: p.Stop(); break;
                case MediaCmd.Pause: p.Pause(); break;
                case MediaCmd.Resume: p.Play(); started = true; break;
                case MediaCmd.Toggle:
                    if (p.Tag as string == "playing") { p.Pause(); p.Tag = null; } else { p.Play(); p.Tag = "playing"; started = true; }
                    continue;
            }
            p.Tag = c.Cmd is MediaCmd.Play or MediaCmd.Resume ? "playing" : null;
        }
        if (started && model.IsPlaying) model.Audio.Fade(1.5);
    }

    void FireTrigger(int t)
    {
        var info = Info(Index);
        if (info == null || t >= info.Triggers.Count) return;
        var steps = info.Triggers[t].Steps;
        if (steps.Count == 0) return;
        int pos = (triggerPos.TryGetValue(t, out var v) ? v : 0) % steps.Count;
        triggerPos[t] = pos + 1;
        Run(steps[pos]);
    }

    public void StopMedia() { foreach (var p in players.Values) p.Pause(); }

    // MARK: GIF

    void LoadGifs(int i)
    {
        var info = Info(i);
        if (info == null || info.Gifs.Count == 0) return;
        var c = Video.SlideCanvas;
        foreach (var g in info.Gifs)
        {
            var frames = GifFrames.Load(g.Path, g.Crop);
            if (frames == null || frames.Frames.Count == 0) continue;
            var img = new Image { Width = g.Rect.Width * c.Width, Height = g.Rect.Height * c.Height, Stretch = Stretch.Fill, Source = frames.Frames[0], IsHitTestVisible = false };
            Canvas.SetLeft(img, g.Rect.X * c.Width); Canvas.SetTop(img, g.Rect.Y * c.Height);
            if (frames.Frames.Count > 1)
            {
                var anim = new ObjectAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(frames.Total) };
                double t = 0;
                for (int k = 0; k < frames.Frames.Count; k++) { anim.KeyFrames.Add(new DiscreteObjectKeyFrame(frames.Frames[k], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t)))); t += frames.Delays[k]; }
                img.BeginAnimation(Image.SourceProperty, anim);
            }
            c.Children.Insert(0, img);
        }
    }

    // MARK: Анимированные фигуры

    void RefreshShapes()
    {
        var info = Info(Index);
        var c = Video.SlideCanvas;
        foreach (var s in shapes.Values) { c.Children.Remove(s.Patch); c.Children.Remove(s.Sprite); }
        shapes.Clear();
        if (info == null || info.AnimatedShapes.Count == 0) return;
        var full = Render(Index); var clean = RenderClean(Index);
        if (full == null || clean == null || full.PixelWidth != clean.PixelWidth || full.PixelHeight != clean.PixelHeight) return;
        var hidden = hiddenShapes.TryGetValue(Index, out var h) ? h : new HashSet<string>(info.InitiallyHidden);
        hiddenShapes[Index] = hidden;
        var moved = movedShapes.TryGetValue(Index, out var mv) ? mv : new();
        var cleanPx = Pixels.Of(clean); var fullPx = Pixels.Of(full);
        var list = new List<(string Id, Image Patch, Image Sprite, Rect R, ShapeOverlayInfo I)>();
        foreach (var (id, r) in info.AnimatedShapes.OrderBy(k => int.TryParse(k.Key, out var n) ? n : 0))
        {
            var src = fullPx;
            var solo = RenderSolo(Index, id);
            if (solo != null && solo.PixelWidth == full.PixelWidth && solo.PixelHeight == full.PixelHeight) src = Pixels.Of(solo);
            var cut = Pixels.CutOut(src, cleanPx, r);
            if (cut == null) continue;
            var oi = new ShapeOverlayInfo { Rect = cut.Value.Rect, Hidden = hidden.Contains(id), Offset = moved.TryGetValue(id, out var o) ? o : new Vector(), Wobble = info.Wobble.TryGetValue(id, out var w) ? w : null };
            var patch = new Image { Source = cut.Value.Patch, Stretch = Stretch.Fill, IsHitTestVisible = false };
            var sprite = new Image { Source = cut.Value.Sprite, Stretch = Stretch.Fill, IsHitTestVisible = false, Opacity = oi.Hidden ? 0 : 1, RenderTransformOrigin = new Point(0.5, 0.5) };
            sprite.RenderTransform = new TransformGroup { Children = { new RotateTransform(), new ScaleTransform(), new TranslateTransform() } };
            list.Add((id, patch, sprite, cut.Value.Rect, oi));
        }
        // фон под всеми фигурами, фигуры — сверху отдельными слоями
        foreach (var l in list) { Place(l.Patch, l.R, new Vector()); c.Children.Add(l.Patch); }
        foreach (var l in list)
        {
            Place(l.Sprite, l.R, l.I.Offset); c.Children.Add(l.Sprite);
            shapes[l.Id] = (l.Patch, l.Sprite, l.R, l.I);
            if (!l.I.Hidden && l.I.Wobble != null) StartWobble(l.Sprite, l.I.Wobble.Value);
        }
    }

    void Place(Image img, Rect r, Vector off)
    {
        var c = Video.SlideCanvas;
        img.Width = r.Width * c.Width; img.Height = r.Height * c.Height;
        Canvas.SetLeft(img, (r.X + off.X) * c.Width); Canvas.SetTop(img, (r.Y + off.Y) * c.Height);
    }

    static RotateTransform Rot(Image s) => (RotateTransform)((TransformGroup)s.RenderTransform).Children[0];
    static ScaleTransform Scl(Image s) => (ScaleTransform)((TransformGroup)s.RenderTransform).Children[1];
    static TranslateTransform Tr(Image s) => (TranslateTransform)((TransformGroup)s.RenderTransform).Children[2];

    static void StartWobble(Image sprite, (double Amplitude, double Period) w)
    {
        var a = w.Amplitude;
        var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(w.Period * 1.6) };
        double d = w.Period * 1.6;
        foreach (var (t, v) in new[] { (0.0, 0.0), (0.1, a), (0.3, -a), (0.5, a), (0.7, -a), (0.85, 0.0), (1.0, 0.0) })
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t * d))));
        Rot(sprite).BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    double FireEffect(int t)
    {
        var info = Info(Index);
        if (info == null || t >= info.EffectTriggers.Count) return 0;
        var steps = info.EffectTriggers[t].Steps;
        int pos = (effectPos.TryGetValue(t, out var v) ? v : 0) % steps.Count;
        effectPos[t] = pos + 1;
        var hidden = hiddenShapes.TryGetValue(Index, out var h) ? h : new HashSet<string>(info.InitiallyHidden);
        double longest = 0;
        foreach (var e in steps[pos])
        {
            if (e.Exit == hidden.Contains(e.ShapeID)) continue;
            if (e.Exit) hidden.Add(e.ShapeID); else hidden.Remove(e.ShapeID);
            Animate(e);
            longest = Math.Max(longest, e.Duration);
        }
        hiddenShapes[Index] = hidden;
        return longest;
    }

    void FireMainStep()
    {
        var info = Info(Index);
        var step = info.MainSteps[mainPos++];
        var hidden = hiddenShapes.TryGetValue(Index, out var h) ? h : new HashSet<string>(info.InitiallyHidden);
        var moved = movedShapes.TryGetValue(Index, out var m) ? m : new();
        foreach (var e in step)
        {
            if (e.Move is Vector mv) moved[e.ShapeID] = (moved.TryGetValue(e.ShapeID, out var cur) ? cur : new Vector()) + mv;
            else
            {
                if (e.Exit == hidden.Contains(e.ShapeID)) continue;
                if (e.Exit) hidden.Add(e.ShapeID); else hidden.Remove(e.ShapeID);
            }
            Animate(e);
        }
        hiddenShapes[Index] = hidden;
        movedShapes[Index] = moved;
    }

    /// Проиграть эффект: вылет, растворение, увеличение или движение по пути
    void Animate(ShapeEffect e)
    {
        if (!shapes.TryGetValue(e.ShapeID, out var s)) return;
        var c = Video.SlideCanvas;
        var sprite = s.Sprite;
        var begin = TimeSpan.FromSeconds(e.Delay);
        var dur = TimeSpan.FromSeconds(e.Duration);
        if (e.Move is Vector mv)
        {
            s.Info.Offset += mv;
            var tr = Tr(sprite);
            double dx = mv.X * c.Width, dy = mv.Y * c.Height;
            // текущий сдвиг переносим в Canvas.Left/Top, анимируем только новый
            var from = new Point(Canvas.GetLeft(sprite), Canvas.GetTop(sprite));
            Canvas.SetLeft(sprite, from.X + dx); Canvas.SetTop(sprite, from.Y + dy);
            tr.BeginAnimation(TranslateTransform.XProperty, null);
            tr.BeginAnimation(TranslateTransform.YProperty, null);
            tr.X = -dx; tr.Y = -dy;
            tr.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-dx, 0, dur) { BeginTime = begin, FillBehavior = FillBehavior.HoldEnd, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-dy, 0, dur) { BeginTime = begin, FillBehavior = FillBehavior.HoldEnd, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            return;
        }
        s.Info.Hidden = e.Exit;
        Rot(sprite).BeginAnimation(RotateTransform.AngleProperty, null);
        var area = new Rect(0, 0, c.Width, c.Height);
        var frame = new Rect(Canvas.GetLeft(sprite), Canvas.GetTop(sprite), sprite.Width, sprite.Height);
        double ox = 0, oy = 0;
        if (e.Preset is 2 or 47 or 49)
        {
            int sub = e.Subtype == 0 ? 4 : e.Subtype;
            if ((sub & 4) != 0) oy = area.Bottom - frame.Top;       // вниз
            if ((sub & 1) != 0) oy = -(frame.Bottom - area.Top);    // вверх
            if ((sub & 2) != 0) ox = area.Right - frame.Left;       // вправо
            if ((sub & 8) != 0) ox = -(frame.Right - area.Left);    // влево
        }
        bool fly = ox != 0 || oy != 0;
        bool zoom = e.Preset is 53 or 23 or 21;
        var ease = new CubicEase { EasingMode = e.Exit ? EasingMode.EaseIn : EasingMode.EaseOut };
        var tr2 = Tr(sprite); var sc = Scl(sprite);
        FillBehavior hold = FillBehavior.HoldEnd;
        if (fly)
        {
            sprite.Opacity = 1;
            tr2.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(e.Exit ? 0 : ox, e.Exit ? ox : 0, dur) { BeginTime = begin, EasingFunction = ease, FillBehavior = hold });
            tr2.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(e.Exit ? 0 : oy, e.Exit ? oy : 0, dur) { BeginTime = begin, EasingFunction = ease, FillBehavior = hold });
            if (!e.Exit) { tr2.X = ox; tr2.Y = oy; }
            var done = new DoubleAnimation(1, e.Exit ? 0 : 1, TimeSpan.FromMilliseconds(1)) { BeginTime = begin + dur };
            sprite.BeginAnimation(UIElement.OpacityProperty, done);
        }
        else
        {
            sprite.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(e.Exit ? 1 : 0, e.Exit ? 0 : 1, dur) { BeginTime = begin, FillBehavior = hold });
            if (zoom)
            {
                var z = new DoubleAnimation(e.Exit ? 1 : 0.2, e.Exit ? 0.2 : 1, dur) { BeginTime = begin, EasingFunction = ease, FillBehavior = hold };
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, z); sc.BeginAnimation(ScaleTransform.ScaleYProperty, z);
            }
        }
        if (!e.Exit && s.Info.Wobble != null)
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = begin + dur };
            t.Tick += (_, _) => { t.Stop(); if (shapes.TryGetValue(e.ShapeID, out var now) && now.Sprite == sprite && !now.Info.Hidden) StartWobble(sprite, s.Info.Wobble.Value); };
            t.Start();
        }
    }
}

/// Пиксели BGRA и вырезание фигуры разницей «полный слайд − чистый слайд»
public static class Pixels
{
    public sealed record Px(byte[] Data, int W, int H);

    public static Px Of(BitmapSource b)
    {
        var f = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        var data = new byte[f.PixelWidth * f.PixelHeight * 4];
        f.CopyPixels(data, f.PixelWidth * 4, 0);
        return new Px(data, f.PixelWidth, f.PixelHeight);
    }

    public static (Rect Rect, BitmapSource Patch, BitmapSource Sprite)? CutOut(Px full, Px clean, Rect r)
    {
        int W = full.W, H = full.H;
        int x0 = Math.Max(0, (int)Math.Floor(r.X * W) - 6), y0 = Math.Max(0, (int)Math.Floor(r.Y * H) - 6);
        int x1 = Math.Min(W, (int)Math.Ceiling(r.Right * W) + 6), y1 = Math.Min(H, (int)Math.Ceiling(r.Bottom * H) + 6);
        int w = x1 - x0, h = y1 - y0;
        if (w < 2 || h < 2) return null;
        var patch = new byte[w * h * 4]; var sprite = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int src = ((y0 + y) * W + x0) * 4, dst = y * w * 4;
            Buffer.BlockCopy(clean.Data, src, patch, dst, w * 4);
            for (int x = 0; x < w * 4; x += 4)
            {
                int i = src + x;
                int d = Math.Abs(full.Data[i] - clean.Data[i]) + Math.Abs(full.Data[i + 1] - clean.Data[i + 1]) + Math.Abs(full.Data[i + 2] - clean.Data[i + 2]);
                if (d >= 30) { sprite[dst + x] = full.Data[i]; sprite[dst + x + 1] = full.Data[i + 1]; sprite[dst + x + 2] = full.Data[i + 2]; sprite[dst + x + 3] = 255; }
            }
        }
        var p = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, patch, w * 4); p.Freeze();
        var s = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, sprite, w * 4); s.Freeze();
        return (new Rect((double)x0 / W, (double)y0 / H, (double)w / W, (double)h / H), p, s);
    }
}

/// Кадры GIF с задержками (с учётом обрезки в PowerPoint)
public sealed class GifFrames
{
    public List<BitmapSource> Frames = new();
    public List<double> Delays = new();
    public double Total;

    public static GifFrames Load(string path, Rect? crop)
    {
        try
        {
            var dec = new GifBitmapDecoder(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            int W = dec.Frames[0].PixelWidth, H = dec.Frames[0].PixelHeight;
            try
            {
                if (dec.Metadata is BitmapMetadata m)
                {
                    W = System.Convert.ToInt32(m.GetQuery("/logscrdesc/Width"));
                    H = System.Convert.ToInt32(m.GetQuery("/logscrdesc/Height"));
                }
            }
            catch { }
            var g = new GifFrames();
            var canvas = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            BitmapSource prev = null;
            foreach (var f in dec.Frames.Take(300))
            {
                var meta = f.Metadata as BitmapMetadata;
                double delay = 0.1; int left = 0, top = 0, disposal = 0;
                try { delay = System.Convert.ToDouble(meta?.GetQuery("/grctlext/Delay") ?? 10) / 100; } catch { }
                try { left = System.Convert.ToInt32(meta?.GetQuery("/imgdesc/Left") ?? 0); top = System.Convert.ToInt32(meta?.GetQuery("/imgdesc/Top") ?? 0); } catch { }
                try { disposal = System.Convert.ToInt32(meta?.GetQuery("/grctlext/Disposal") ?? 0); } catch { }
                if (delay < 0.02) delay = 0.1;
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    if (prev != null) dc.DrawImage(prev, new Rect(0, 0, W, H));
                    dc.DrawImage(f, new Rect(left, top, f.PixelWidth, f.PixelHeight));
                }
                var rt = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                rt.Render(dv); rt.Freeze();
                BitmapSource frame = rt;
                if (crop is Rect c)
                {
                    var cr = new Int32Rect((int)(c.X * W), (int)(c.Y * H), Math.Max(1, (int)(c.Width * W)), Math.Max(1, (int)(c.Height * H)));
                    if (cr.X + cr.Width <= W && cr.Y + cr.Height <= H) { var cb = new CroppedBitmap(rt, cr); cb.Freeze(); frame = cb; }
                }
                g.Frames.Add(frame); g.Delays.Add(delay); g.Total += delay;
                prev = disposal == 2 ? null : rt;
            }
            return g;
        }
        catch { return null; }
    }
}
