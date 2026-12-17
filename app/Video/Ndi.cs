using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;

namespace TaspaMix;

/// NDI Runtime (ставится вместе с бесплатными NDI Tools) — загружается во время работы
public sealed class NdiLib
{
    public static readonly NdiLib Shared = new();
    public string LoadedFrom { get; private set; }
    public bool IsAvailable => LoadedFrom != null;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate bool InitFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr FindCreateFn(IntPtr settings);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr FindSourcesFn(IntPtr finder, out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void DestroyFn(IntPtr p);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr RecvCreateFn(IntPtr settings);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int CaptureFn(IntPtr recv, IntPtr video, IntPtr audio, IntPtr meta, uint timeoutMs);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void FreeFn(IntPtr recv, IntPtr frame);

    public FindCreateFn FindCreate; public FindSourcesFn FindSources; public DestroyFn FindDestroy;
    public RecvCreateFn RecvCreate; public DestroyFn RecvDestroy; public CaptureFn Capture; public FreeFn FreeVideo, FreeAudio;

    static IEnumerable<string> Candidates()
    {
        foreach (var key in new[] { "NDI_RUNTIME_DIR_V6", "NDI_RUNTIME_DIR_V5" })
            if (Environment.GetEnvironmentVariable(key) is string d && d.Length > 0) yield return Path.Combine(d, "Processing.NDI.Lib.x64.dll");
        yield return Path.Combine(AppContext.BaseDirectory, "Processing.NDI.Lib.x64.dll");
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var dir in new[] { @"NDI\NDI 6 Runtime\v6", @"NDI\NDI 6 Tools\Runtime", @"NDI\NDI 5 Runtime\v5", @"NDI\NDI 5 Tools\Runtime", @"NDI\NDI 6 SDK\Bin\x64", @"NDI\NDI 5 SDK\Bin\x64" })
            yield return Path.Combine(pf, dir, "Processing.NDI.Lib.x64.dll");
        var ndiRoot = Path.Combine(pf, "NDI");
        if (Directory.Exists(ndiRoot))
            foreach (var f in SafeFind(ndiRoot)) yield return f;
    }

    static IEnumerable<string> SafeFind(string root)
    {
        try { return Directory.EnumerateFiles(root, "Processing.NDI.Lib.x64.dll", SearchOption.AllDirectories).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    NdiLib()
    {
        foreach (var path in Candidates())
        {
            if (!File.Exists(path)) continue;
            try
            {
                var h = NativeLibrary.Load(path);
                T F<T>(string n) where T : Delegate => NativeLibrary.TryGetExport(h, n, out var p) ? Marshal.GetDelegateForFunctionPointer<T>(p) : null;
                var init = F<InitFn>("NDIlib_initialize");
                if (init == null || !init()) continue;
                FindCreate = F<FindCreateFn>("NDIlib_find_create_v2");
                FindSources = F<FindSourcesFn>("NDIlib_find_get_current_sources");
                FindDestroy = F<DestroyFn>("NDIlib_find_destroy");
                RecvCreate = F<RecvCreateFn>("NDIlib_recv_create_v3");
                RecvDestroy = F<DestroyFn>("NDIlib_recv_destroy");
                Capture = F<CaptureFn>("NDIlib_recv_capture_v2");
                FreeVideo = F<FreeFn>("NDIlib_recv_free_video_v2");
                FreeAudio = F<FreeFn>("NDIlib_recv_free_audio_v2");
                if (FindCreate != null && FindSources != null && RecvCreate != null && Capture != null && FreeVideo != null) { LoadedFrom = path; return; }
            }
            catch { }
        }
    }
}

/// Поиск источников NDI в сети (раз в 2 секунды)
public sealed class NdiFinder
{
    public static readonly NdiFinder Shared = new();
    public List<string> Sources { get; private set; } = new();
    public bool Searching { get; private set; }
    public event Action Changed;
    IntPtr finder;
    System.Threading.Timer timer;

    public void Start()
    {
        var lib = NdiLib.Shared;
        if (timer != null || !lib.IsAvailable) return;
        Searching = true;
        timer = new System.Threading.Timer(_ =>
        {
            try
            {
                if (finder == IntPtr.Zero)
                {
                    var s = Marshal.AllocHGlobal(24);
                    for (int i = 0; i < 24; i++) Marshal.WriteByte(s, i, 0);
                    Marshal.WriteByte(s, 0, 1);   // show_local_sources
                    finder = lib.FindCreate(s);
                }
                if (finder == IntPtr.Zero) return;
                var arr = lib.FindSources(finder, out uint n);
                var names = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var namePtr = Marshal.ReadIntPtr(arr, i * 16);
                    var name = Marshal.PtrToStringUTF8(namePtr);
                    if (!string.IsNullOrEmpty(name)) names.Add(name);
                }
                names.Sort();
                if (!names.SequenceEqual(Sources))
                {
                    Sources = names;
                    Application.Current?.Dispatcher.BeginInvoke(() => Changed?.Invoke());
                }
            }
            catch { }
        }, null, 0, 2000);
    }
}

/// Приём одного источника NDI: кадры BGRA в WriteableBitmap, звук — в общий микшер (выход «Зал»)
public sealed class NdiReceiver : IDisposable
{
    readonly string name;
    IntPtr recv, nameStr, settings, videoFrame, audioFrame;
    Thread thread;
    volatile bool running;
    public WriteableBitmap Bitmap { get; private set; }
    public event Action<WriteableBitmap> Frame;
    readonly bool withAudio;
    NdiAudio audio;
    public bool Muted { get => audio?.Muted ?? true; set { if (audio != null) audio.Muted = value; } }

    public NdiReceiver(string sourceName, bool withAudio)
    {
        name = sourceName; this.withAudio = withAudio;
        var lib = NdiLib.Shared;
        if (!lib.IsAvailable) return;
        nameStr = Marshal.StringToCoTaskMemUTF8(name);
        settings = Marshal.AllocHGlobal(48);
        for (int i = 0; i < 48; i++) Marshal.WriteByte(settings, i, 0);
        Marshal.WriteIntPtr(settings, 0, nameStr);   // source.p_ndi_name
        Marshal.WriteInt32(settings, 16, 0);        // BGRX_BGRA
        Marshal.WriteInt32(settings, 20, 100);      // highest bandwidth
        Marshal.WriteByte(settings, 24, 1);         // allow fields
        recv = lib.RecvCreate(settings);
        if (recv == IntPtr.Zero) return;
        videoFrame = Marshal.AllocHGlobal(96);
        audioFrame = Marshal.AllocHGlobal(80);
        if (withAudio)
        {
            audio = new NdiAudio(AppModel.Shared.Audio.Rate);
            AppModel.Shared.Audio.AddExtra(audio);
        }
        running = true;
        thread = new Thread(Loop) { IsBackground = true, Name = "NDI " + name };
        thread.Start();
    }

    void Loop()
    {
        var lib = NdiLib.Shared;
        while (running)
        {
            int t;
            try { t = lib.Capture(recv, videoFrame, withAudio ? audioFrame : IntPtr.Zero, IntPtr.Zero, 200); }
            catch { break; }
            if (t == 1)
            {
                int w = Marshal.ReadInt32(videoFrame, 0), h = Marshal.ReadInt32(videoFrame, 4);
                var data = Marshal.ReadIntPtr(videoFrame, 40);
                int stride = Marshal.ReadInt32(videoFrame, 48);
                if (w > 0 && h > 0 && data != IntPtr.Zero)
                {
                    var bytes = new byte[stride * h];
                    Marshal.Copy(data, bytes, 0, bytes.Length);
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        if (!running) return;
                        if (Bitmap == null || Bitmap.PixelWidth != w || Bitmap.PixelHeight != h)
                            Bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                        Bitmap.WritePixels(new Int32Rect(0, 0, w, h), bytes, stride, 0);
                        Frame?.Invoke(Bitmap);
                    });
                }
                lib.FreeVideo(recv, videoFrame);
            }
            else if (t == 2)
            {
                int rate = Marshal.ReadInt32(audioFrame, 0), ch = Marshal.ReadInt32(audioFrame, 4), n = Marshal.ReadInt32(audioFrame, 8);
                var data = Marshal.ReadIntPtr(audioFrame, 24);
                int cs = Marshal.ReadInt32(audioFrame, 32);
                if (audio != null && data != IntPtr.Zero && n > 0 && ch > 0)
                {
                    var l = new float[n]; var r = new float[n];
                    Marshal.Copy(data, l, 0, n);
                    Marshal.Copy(ch > 1 ? data + cs : data, r, 0, n);
                    audio.Push(l, r, rate);
                }
                lib.FreeAudio?.Invoke(recv, audioFrame);
            }
        }
    }

    public void Dispose()
    {
        running = false;
        thread?.Join(500);
        if (audio != null) AppModel.Shared.Audio.RemoveExtra(audio);
        if (recv != IntPtr.Zero) try { NdiLib.Shared.RecvDestroy?.Invoke(recv); } catch { }
        recv = IntPtr.Zero;
        foreach (var p in new[] { settings, videoFrame, audioFrame }) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        if (nameStr != IntPtr.Zero) Marshal.FreeCoTaskMem(nameStr);
        settings = videoFrame = audioFrame = nameStr = IntPtr.Zero;
    }
}

/// Звук NDI: кольцевой буфер, пересчёт частоты
sealed class NdiAudio : ISampleProvider
{
    public WaveFormat WaveFormat { get; }
    readonly float[] ring;
    int write, read, count;
    readonly object gate = new();
    public bool Muted;
    readonly int rate;

    public NdiAudio(int rate) { this.rate = rate; WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2); ring = new float[rate * 2 * 2]; }

    public void Push(float[] l, float[] r, int srcRate)
    {
        lock (gate)
        {
            double ratio = (double)srcRate / rate;
            int outN = (int)(l.Length / ratio);
            for (int i = 0; i < outN; i++)
            {
                int s = Math.Min(l.Length - 1, (int)(i * ratio));
                Put(l[s]); Put(r[s]);
            }
        }
    }

    void Put(float v)
    {
        ring[write] = v; write = (write + 1) % ring.Length;
        if (count < ring.Length) count++; else read = (read + 1) % ring.Length;
    }

    public int Read(float[] buffer, int offset, int c)
    {
        lock (gate)
        {
            for (int i = 0; i < c; i++)
            {
                if (count > 0) { buffer[offset + i] = Muted ? 0 : ring[read]; read = (read + 1) % ring.Length; count--; }
                else buffer[offset + i] = 0;
            }
        }
        return c;
    }
}
