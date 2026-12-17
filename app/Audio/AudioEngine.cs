using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace TaspaMix;

public record AudioDevice(string Id, string Name);

public static class AudioDevices
{
    public static List<AudioDevice> Outputs()
    {
        var list = new List<AudioDevice>();
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) list.Add(new AudioDevice(d.ID, d.FriendlyName));
        }
        catch { }
        return list;
    }

    public static MMDevice Find(string id)
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            if (!string.IsNullOrEmpty(id))
                foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) if (d.ID == id) return d;
            return en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch { return null; }
    }

    public static string DefaultId() { try { using var en = new MMDeviceEnumerator(); return en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID; } catch { return null; } }
}

/// Открывает аудиофайл и отдаёт стерео float с нужной частотой
public sealed class AudioSource : IDisposable
{
    public WaveStream Reader { get; }
    readonly int rate;
    ISampleProvider output;
    public TimeSpan Duration => Reader.TotalTime;

    public AudioSource(string path, int rate)
    {
        this.rate = rate;
        var ext = Formats.Ext(path);
        if (ext is "ogg" or "oga") Reader = new NAudio.Vorbis.VorbisWaveReader(path);
        else
        {
            try { Reader = new AudioFileReader(path); }
            catch { Reader = new MediaFoundationReader(path); }
        }
        Build();
    }

    void Build()
    {
        ISampleProvider sp = Reader as ISampleProvider ?? Reader.ToSampleProvider();
        if (sp.WaveFormat.Channels == 1) sp = new MonoToStereoSampleProvider(sp);
        else if (sp.WaveFormat.Channels > 2) sp = new MultiplexingSampleProvider(new[] { sp }, 2);
        if (sp.WaveFormat.SampleRate != rate) sp = new WdlResamplingSampleProvider(sp, rate);
        output = sp;
    }

    public double Position
    {
        get => Reader.CurrentTime.TotalSeconds;
        set { try { Reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(value, 0, Math.Max(0, Duration.TotalSeconds - 0.05))); } catch { } Build(); }
    }

    public int Read(float[] buffer, int offset, int count) => output.Read(buffer, offset, count);
    public void Dispose() { try { Reader.Dispose(); } catch { } }

    public static double DurationOf(string path)
    {
        try { using var s = new AudioSource(path, 44100); return s.Duration.TotalSeconds; } catch { return 0; }
    }
}

/// Одна музыкальная дека: файл, пауза, плавная громкость, VOCAL, конец трека
public sealed class Deck : ISampleProvider
{
    public WaveFormat WaveFormat { get; }
    readonly object gate = new();
    AudioSource src;
    public string Path { get; private set; }
    public bool Playing { get; private set; }
    public double EndAt { get; set; } = double.MaxValue;
    float gain = 1, target = 1, step;
    bool stopWhenSilent;
    public bool VocalCut;
    readonly BiQuadFilter bassL, bassR;
    public event Action<Deck> Finished;
    public float Peak;

    public Deck(int rate)
    {
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        bassL = BiQuadFilter.LowPassFilter(rate, 160, 0.7f);
        bassR = BiQuadFilter.LowPassFilter(rate, 160, 0.7f);
    }

    public bool Load(string path, double start, double endAt, out string error)
    {
        error = null;
        AudioSource s;
        try { s = new AudioSource(path, WaveFormat.SampleRate); }
        catch (Exception e) { error = e.Message; return false; }
        if (start > 0) s.Position = start;
        lock (gate)
        {
            src?.Dispose();
            src = s; Path = path; EndAt = endAt > 0 ? endAt : double.MaxValue;
            Playing = false; stopWhenSilent = false;
        }
        return true;
    }

    public void Unload() { lock (gate) { src?.Dispose(); src = null; Path = null; Playing = false; } }
    public double Position { get { lock (gate) return src?.Position ?? 0; } }
    public double Duration { get { lock (gate) return src?.Duration.TotalSeconds ?? 0; } }
    public void Seek(double t) { lock (gate) { if (src != null) src.Position = t; } }
    public void Play() { lock (gate) { if (src != null) { Playing = true; stopWhenSilent = false; } } }
    public void Pause() { lock (gate) Playing = false; }

    /// Плавно к громкости за seconds; stop — после затихания остановить
    public void Ramp(float to, double seconds, bool stop = false)
    {
        lock (gate)
        {
            target = to;
            int frames = Math.Max(1, (int)(seconds * WaveFormat.SampleRate));
            step = Math.Abs(to - gain) / frames;
            if (seconds <= 0) { gain = to; step = 0; }
            stopWhenSilent = stop;
        }
    }
    public void SetGain(float g) { lock (gate) { gain = target = g; step = 0; } }
    public float Gain { get { lock (gate) return gain; } }

    public int Read(float[] buffer, int offset, int count)
    {
        bool ended = false;
        lock (gate)
        {
            if (!Playing || src == null) { Array.Clear(buffer, offset, count); return count; }
            int n = 0;
            try { n = src.Read(buffer, offset, count); } catch { n = 0; }
            if (n < count) Array.Clear(buffer, offset + n, count - n);
            if (n == 0 || src.Position >= EndAt) ended = true;
            float pk = 0;
            for (int i = offset; i < offset + count - 1; i += 2)
            {
                float l = buffer[i], r = buffer[i + 1];
                if (VocalCut)
                {
                    float side = (l - r) * 0.5f, mid = (l + r) * 0.5f;
                    float bl = bassL.Transform(mid), br = bassR.Transform(mid);
                    l = side + bl; r = -side + br;
                }
                if (gain != target)
                {
                    if (gain < target) gain = Math.Min(target, gain + step); else gain = Math.Max(target, gain - step);
                }
                l *= gain; r *= gain;
                buffer[i] = l; buffer[i + 1] = r;
                pk = Math.Max(pk, Math.Max(Math.Abs(l), Math.Abs(r)));
            }
            Peak = pk;
            if (stopWhenSilent && gain <= 0.0001f) { Playing = false; stopWhenSilent = false; }
            if (ended) Playing = false;
        }
        if (ended) Finished?.Invoke(this);
        return count;
    }
}

/// 10-полосный эквалайзер + предусиление
public sealed class Equalizer : ISampleProvider
{
    readonly ISampleProvider source;
    public WaveFormat WaveFormat => source.WaveFormat;
    public static readonly float[] Bands = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    readonly BiQuadFilter[,] filters = new BiQuadFilter[2, 10];
    float[] gains = new float[10];
    float pre = 1;
    public bool Enabled;
    volatile bool dirty = true;
    public float ExtraGain = 1;   // выравнивание громкости

    public Equalizer(ISampleProvider s) { source = s; }

    public void Set(bool on, IList<double> g, double preampDb)
    {
        Enabled = on;
        for (int i = 0; i < 10; i++) gains[i] = (float)(i < g.Count ? g[i] : 0);
        pre = (float)Math.Pow(10, preampDb / 20);
        dirty = true;
    }

    void Rebuild()
    {
        int rate = WaveFormat.SampleRate;
        for (int c = 0; c < 2; c++)
            for (int b = 0; b < 10; b++)
            {
                float f = Math.Min(Bands[b], rate / 2f - 100);
                if (filters[c, b] == null) filters[c, b] = BiQuadFilter.PeakingEQ(rate, f, 1.0f, gains[b]);
                else filters[c, b].SetPeakingEq(rate, f, 1.0f, gains[b]);
            }
        dirty = false;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int n = source.Read(buffer, offset, count);
        float g = ExtraGain;
        if (!Enabled)
        {
            if (g != 1) for (int i = offset; i < offset + n; i++) buffer[i] *= g;
            return n;
        }
        if (dirty) Rebuild();
        float p = pre * g;
        for (int i = offset; i < offset + n - 1; i += 2)
        {
            float l = buffer[i] * p, r = buffer[i + 1] * p;
            for (int b = 0; b < 10; b++)
            {
                if (gains[b] == 0) continue;
                l = filters[0, b].Transform(l); r = filters[1, b].Transform(r);
            }
            buffer[i] = l; buffer[i + 1] = r;
        }
        return n;
    }
}

/// Скорость без смены тона и тон без смены скорости (SoundTouch)
public sealed class TempoPitch : ISampleProvider
{
    readonly ISampleProvider source;
    public WaveFormat WaveFormat => source.WaveFormat;
    readonly SoundTouch.SoundTouchProcessor st = new();
    readonly float[] inBuf = new float[8192];
    double tempo = 1, pitch = 0;
    bool active;
    readonly object gate = new();

    public TempoPitch(ISampleProvider s)
    {
        source = s;
        st.SampleRate = s.WaveFormat.SampleRate;
        st.Channels = 2;
    }

    public void Set(double t, double semitones)
    {
        lock (gate)
        {
            tempo = t; pitch = semitones;
            bool on = Math.Abs(t - 1) > 0.001 || Math.Abs(semitones) > 0.01;
            if (on != active) st.Clear();
            active = on;
            st.Tempo = t; st.PitchSemiTones = semitones;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (gate)
        {
            if (!active) return source.Read(buffer, offset, count);
            int frames = count / 2, got = 0;
            var outSpan = buffer.AsSpan(offset, count);
            int guard = 0;
            while (got < frames && guard++ < 64)
            {
                int r = st.ReceiveSamples(outSpan.Slice(got * 2), frames - got);
                got += r;
                if (got >= frames) break;
                int n = source.Read(inBuf, 0, inBuf.Length);
                if (n <= 0) break;
                st.PutSamples(inBuf.AsSpan(0, n), n / 2);
            }
            if (got < frames) outSpan.Slice(got * 2).Clear();
            return count;
        }
    }
}

/// Готовый звук тычки в памяти — старт без задержки
public sealed class CachedSound
{
    public float[] Data { get; }
    public CachedSound(string path, int rate)
    {
        using var s = new AudioSource(path, rate);
        var list = new List<float>((int)(s.Duration.TotalSeconds * rate * 2) + 1024);
        var buf = new float[rate * 2];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0) list.AddRange(buf.AsSpan(0, n).ToArray());
        Data = list.ToArray();
    }
}

public sealed class PadVoice : ISampleProvider
{
    public WaveFormat WaveFormat { get; }
    readonly CachedSound sound;
    int pos;
    public bool Loop;
    public float Volume = 1;
    float gain = 1, step;
    bool fading;
    public bool Done { get; private set; }
    public int Slot;

    public PadVoice(CachedSound s, int rate) { sound = s; WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2); }

    public void FadeOut(double seconds)
    {
        if (seconds <= 0) { Done = true; return; }
        fading = true;
        step = 1f / Math.Max(1, (int)(seconds * WaveFormat.SampleRate));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (Done) return 0;
        var d = sound.Data;
        int written = 0;
        while (written < count)
        {
            if (pos >= d.Length)
            {
                if (Loop && d.Length > 0) pos = 0; else { Done = true; break; }
            }
            int n = Math.Min(count - written, d.Length - pos);
            for (int i = 0; i < n; i++)
            {
                if (fading) { gain -= step / 2; if (gain <= 0) { gain = 0; Done = true; } }
                buffer[offset + written + i] = d[pos + i] * Volume * gain;
            }
            pos += n; written += n;
            if (Done) break;
        }
        return written;
    }
}

/// Мягкий лимитер на общем выходе + индикатор уровня
public sealed class Limiter : ISampleProvider
{
    readonly ISampleProvider source;
    public WaveFormat WaveFormat => source.WaveFormat;
    public bool Enabled = true;
    float g = 1;
    public float Level, Peak;
    public DateTime LastClip = DateTime.MinValue;

    public Limiter(ISampleProvider s) { source = s; }

    public int Read(float[] buffer, int offset, int count)
    {
        int n = source.Read(buffer, offset, count);
        float pk = 0;
        for (int i = offset; i < offset + n; i++)
        {
            float x = buffer[i];
            if (Enabled)
            {
                float a = Math.Abs(x * g);
                if (a > 0.97f) g = 0.97f / Math.Max(1e-6f, Math.Abs(x));
                else g = Math.Min(1, g + 0.00002f);
                x *= g;
                x = Math.Clamp(x, -0.999f, 0.999f);
            }
            buffer[i] = x;
            float ax = Math.Abs(x);
            if (ax > pk) pk = ax;
        }
        Peak = pk;
        Level = Level * 0.7f + pk * 0.3f;
        if (pk >= 0.97f) LastClip = DateTime.Now;
        return n;
    }
}

/// Громкость с плавным приглушением
public sealed class SmoothGain : ISampleProvider
{
    readonly ISampleProvider source;
    public WaveFormat WaveFormat => source.WaveFormat;
    public float Target = 1;
    float g = 1;
    public float Speed = 0.0004f;
    public SmoothGain(ISampleProvider s) { source = s; }
    public int Read(float[] buffer, int offset, int count)
    {
        int n = source.Read(buffer, offset, count);
        for (int i = offset; i < offset + n; i++)
        {
            if (g < Target) g = Math.Min(Target, g + Speed); else if (g > Target) g = Math.Max(Target, g - Speed);
            buffer[i] *= g;
        }
        return n;
    }
}

public sealed class AudioEngine : IDisposable
{
    public int Rate { get; private set; } = 48000;
    WasapiOut hall;
    MixingSampleProvider master, musicMix, padMix;
    public Deck[] Decks { get; private set; }
    public int Current { get; private set; }
    public Deck Deck => Decks[Current];
    Equalizer eq;
    TempoPitch tempo;
    SmoothGain musicGain, padGain;
    public Limiter Limiter { get; private set; }
    readonly Dictionary<string, CachedSound> padCache = new();
    readonly List<PadVoice> voices = new();
    readonly object voiceGate = new();
    public event Action<int> PadEnded;
    public event Action TrackFinished;
    public string HallDeviceId { get; private set; }
    public string LastError;

    double musicVolume = 1, duckLevel = 0.35;
    bool duckEnabled = true;
    public double PadVolume = 1;
    public double PadFadeOut = 0.3;

    // CUE
    WasapiOut cueOut;
    AudioSource cueSrc;
    public string CuePath { get; private set; }
    public string CueDeviceId;

    // Дополнительные источники (звук NDI)
    readonly List<ISampleProvider> extras = new();

    public AudioEngine(string hallId) { Start(hallId); }

    void Start(string hallId)
    {
        var dev = AudioDevices.Find(hallId);
        try { if (dev != null) Rate = dev.AudioClient.MixFormat.SampleRate; } catch { Rate = 48000; }
        if (Rate < 22050 || Rate > 192000) Rate = 48000;
        var fmt = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
        Decks = new[] { new Deck(Rate), new Deck(Rate) };
        foreach (var d in Decks) d.Finished += OnDeckFinished;
        musicMix = new MixingSampleProvider(fmt) { ReadFully = true };
        musicMix.AddMixerInput(Decks[0]); musicMix.AddMixerInput(Decks[1]);
        eq = new Equalizer(musicMix);
        tempo = new TempoPitch(eq);
        musicGain = new SmoothGain(tempo);
        padMix = new MixingSampleProvider(fmt) { ReadFully = true };
        padGain = new SmoothGain(padMix) { Speed = 0.01f };
        master = new MixingSampleProvider(fmt) { ReadFully = true };
        master.AddMixerInput(musicGain);
        master.AddMixerInput(padGain);
        foreach (var e in extras) master.AddMixerInput(e);
        Limiter = new Limiter(master);
        try
        {
            hall = dev != null ? new WasapiOut(dev, AudioClientShareMode.Shared, true, 60) : new WasapiOut(AudioClientShareMode.Shared, 60);
            hall.Init(new SampleToWaveProvider(Limiter));
            hall.Play();
            HallDeviceId = hallId;
        }
        catch (Exception e) { LastError = e.Message; }
    }

    public bool SwitchHall(string id)
    {
        string path = Deck.Path; double pos = Deck.Position; bool playing = Deck.Playing; double end = Deck.EndAt;
        var eqState = (eq.Enabled, gains: eqGains, pre: eqPre);
        try { hall?.Stop(); hall?.Dispose(); } catch { }
        foreach (var d in Decks) d.Unload();
        lock (voiceGate) voices.Clear();
        Start(id);
        eq.Set(eqState.Enabled, eqState.gains, eqState.pre);
        ApplyMusicGain();
        if (path != null && Deck.Load(path, pos, end == double.MaxValue ? 0 : end, out _) && playing) Deck.Play();
        return LastError == null;
    }

    List<double> eqGains = Enumerable.Repeat(0.0, 10).ToList();
    double eqPre;
    public void SetEq(bool on, IList<double> gains, double pre) { eqGains = gains.ToList(); eqPre = pre; eq.Set(on, gains, pre); }
    public void SetTempoPitch(double t, double p) => tempo.Set(t, p);
    public void SetNormalizeGain(float g) => eq.ExtraGain = g;

    public void SetMusicVolume(double v) { musicVolume = v; ApplyMusicGain(); }
    public void SetDuck(bool on, double level) { duckEnabled = on; duckLevel = level; ApplyMusicGain(); }
    public void SetPadVolume(double v) { PadVolume = v; padGain.Target = (float)v; }
    public bool AnyPadPlaying { get { lock (voiceGate) return voices.Any(v => !v.Done); } }

    void ApplyMusicGain()
    {
        bool ducked = duckEnabled && AnyPadPlaying;
        musicGain.Target = (float)(musicVolume * (ducked ? duckLevel : 1));
    }

    // MARK: Музыка

    public bool Load(string path, double start, double end, out string error) => Deck.Load(path, start, end, out error);

    /// Начать трек; crossfade > 0 — плавно сменить текущий
    public bool PlayTrack(string path, double start, double end, double crossfade, out string error)
    {
        var old = Deck;
        if (crossfade > 0 && old.Playing)
        {
            int next = 1 - Current;
            if (!Decks[next].Load(path, start, end, out error)) return false;
            Decks[next].SetGain(0);
            Decks[next].VocalCut = old.VocalCut;
            Decks[next].Play();
            Decks[next].Ramp(1, crossfade);
            old.Ramp(0, crossfade, stop: true);
            Current = next;
            return true;
        }
        Decks[1 - Current].Pause();
        if (!old.Load(path, start, end, out error)) return false;
        old.SetGain(1);
        old.Play();
        return true;
    }

    public void Fade(double seconds = 2.5) => Deck.Ramp(0, seconds, stop: true);
    public void StopMusic() { foreach (var d in Decks) d.Pause(); }
    public bool Vocal { get => Deck.VocalCut; set { foreach (var d in Decks) d.VocalCut = value; } }

    void OnDeckFinished(Deck d)
    {
        if (d != Deck) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => TrackFinished?.Invoke());
    }

    // MARK: Тычки

    public bool PlayPad(int slot, string path, PadMode mode, float volume, out string error)
    {
        error = null;
        try
        {
            if (!padCache.TryGetValue(path, out var snd))
            {
                snd = new CachedSound(path, Rate);
                if (padCache.Count > 60) padCache.Clear();
                padCache[path] = snd;
            }
            var v = new PadVoice(snd, Rate) { Loop = mode != PadMode.once, Volume = volume, Slot = slot };
            lock (voiceGate) voices.Add(v);
            padMix.AddMixerInput(new Watch(v, () => VoiceEnded(v)));
            ApplyMusicGain();
            return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }

    sealed class Watch : ISampleProvider
    {
        readonly PadVoice v; readonly Action done; bool fired;
        public Watch(PadVoice v, Action done) { this.v = v; this.done = done; }
        public WaveFormat WaveFormat => v.WaveFormat;
        public int Read(float[] b, int o, int c) { int n = v.Read(b, o, c); if (n < c && !fired) { fired = true; done(); } return n; }
    }

    void VoiceEnded(PadVoice v)
    {
        lock (voiceGate) voices.Remove(v);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { ApplyMusicGain(); PadEnded?.Invoke(v.Slot); });
    }

    public bool IsPadPlaying(int slot) { lock (voiceGate) return voices.Any(v => v.Slot == slot && !v.Done); }
    public void StopPad(int slot) { lock (voiceGate) foreach (var v in voices.Where(v => v.Slot == slot)) v.FadeOut(PadFadeOut); }
    public void StopAllPads() { lock (voiceGate) foreach (var v in voices) v.FadeOut(PadFadeOut); }
    public HashSet<int> PlayingPads() { lock (voiceGate) return voices.Where(v => !v.Done).Select(v => v.Slot).ToHashSet(); }

    // MARK: CUE (наушники)

    public bool CueSameAsHall => (CueDeviceId ?? AudioDevices.DefaultId()) == (HallDeviceId ?? AudioDevices.DefaultId());

    public bool ToggleCue(string path, double start)
    {
        if (CuePath == path && cueOut != null) { StopCue(); return false; }
        StopCue();
        try
        {
            var dev = AudioDevices.Find(CueDeviceId);
            int rate = 48000;
            try { rate = dev?.AudioClient.MixFormat.SampleRate ?? 48000; } catch { }
            cueSrc = new AudioSource(path, rate);
            if (start > 0) cueSrc.Position = start;
            cueOut = dev != null ? new WasapiOut(dev, AudioClientShareMode.Shared, true, 80) : new WasapiOut();
            cueOut.Init(new SampleToWaveProvider(new CueProvider(cueSrc, rate)));
            cueOut.Play();
            CuePath = path;
            return true;
        }
        catch (Exception e) { LastError = e.Message; StopCue(); return false; }
    }

    sealed class CueProvider : ISampleProvider
    {
        readonly AudioSource s;
        public CueProvider(AudioSource s, int rate) { this.s = s; WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2); }
        public WaveFormat WaveFormat { get; }
        public int Read(float[] b, int o, int c) { int n = s.Read(b, o, c); return n; }
    }

    public void StopCue()
    {
        try { cueOut?.Stop(); cueOut?.Dispose(); } catch { }
        cueSrc?.Dispose();
        cueOut = null; cueSrc = null; CuePath = null;
    }

    // MARK: Внешние источники (NDI)

    public void AddExtra(ISampleProvider p) { extras.Add(p); master.AddMixerInput(p); }
    public void RemoveExtra(ISampleProvider p) { extras.Remove(p); master.RemoveMixerInput(p); }

    public void StopAll()
    {
        StopMusic();
        StopAllPads();
        StopCue();
    }

    public void Dispose()
    {
        try { hall?.Stop(); hall?.Dispose(); } catch { }
        StopCue();
    }
}
