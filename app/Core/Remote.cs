using System.IO;
using System.IO.Pipes;
using System.Windows;
using Microsoft.Win32;
using NAudio.Midi;
using static TaspaMix.Loc;

namespace TaspaMix;

/// taspamix://… для Stream Deck: протокол в реестре + одна копия программы (именованный канал)
public static class Remote
{
    const string PipeName = "taspaMIX-remote";
    static Mutex mutex;

    /// true — это первая копия программы; иначе аргументы переданы ей и надо выйти
    public static bool ClaimSingleInstance(string[] args, int waitMs = 0)
    {
        mutex = new Mutex(false, "taspaMIX-single-instance");
        bool first;
        try { first = mutex.WaitOne(waitMs); } catch (AbandonedMutexException) { first = true; }
        if (first) return true;
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            c.Connect(1500);
            using var w = new StreamWriter(c);
            w.WriteLine(args.Length > 0 ? string.Join("\n", args) : "show");
        }
        catch { }
        return false;
    }

    public static void StartServer(Action<string> onMessage)
    {
        new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1);
                    s.WaitForConnection();
                    using var r = new StreamReader(s);
                    var text = r.ReadToEnd();
                    foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                        Application.Current?.Dispatcher.BeginInvoke(() => onMessage(line.Trim()));
                }
                catch { Thread.Sleep(500); }
            }
        }) { IsBackground = true, Name = "taspaMIX remote" }.Start();
    }

    /// Зарегистрировать taspamix:// для текущего пользователя
    public static void RegisterProtocol()
    {
        try
        {
            var exe = Environment.ProcessPath;
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\taspamix");
            k.SetValue("", "URL:taspaMIX");
            k.SetValue("URL Protocol", "");
            using var icon = k.CreateSubKey("DefaultIcon"); icon.SetValue("", $"\"{exe}\",0");
            using var cmd = k.CreateSubKey(@"shell\open\command"); cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        catch { }
    }

    /// taspamix://pad/5 → "pad-5", taspamix://slide/next → "slide-next"
    public static string CommandId(string url)
    {
        if (!url.StartsWith("taspamix:", StringComparison.OrdinalIgnoreCase)) return null;
        var rest = url[9..].Trim('/').ToLowerInvariant();
        rest = rest.Split('?')[0];
        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? null : string.Join("-", parts);
    }
}

/// Приём MIDI со всех подключённых контроллеров
public sealed class MidiInput
{
    public static readonly MidiInput Shared = new();
    readonly List<MidiIn> ins = new();
    public List<string> Sources { get; } = new();
    public string LastMessage = "";
    public event Action<MIDIBinding> Message;
    public event Action Changed;

    public void Start()
    {
        foreach (var i in ins) { try { i.Stop(); i.Dispose(); } catch { } }
        ins.Clear(); Sources.Clear();
        for (int d = 0; d < MidiIn.NumberOfDevices; d++)
        {
            try
            {
                var name = MidiIn.DeviceInfo(d).ProductName;
                var m = new MidiIn(d);
                m.MessageReceived += (_, e) => Handle(e.RawMessage);
                m.Start();
                ins.Add(m); Sources.Add(name);
            }
            catch { }
        }
        Changed?.Invoke();
    }

    void Handle(int raw)
    {
        byte status = (byte)(raw & 0xF0), ch = (byte)(raw & 0x0F), num = (byte)((raw >> 8) & 0x7F), val = (byte)((raw >> 16) & 0x7F);
        if (status == 0x90 && val == 0) return;                // note off
        if (status != 0x90 && status != 0xB0) return;
        if (status == 0xB0 && val == 0) return;                // отпускание кнопки CC
        var b = new MIDIBinding { Status = status, Channel = ch, Number = num };
        Application.Current?.Dispatcher.BeginInvoke(() => { LastMessage = b.Label; Message?.Invoke(b); Changed?.Invoke(); });
    }
}
