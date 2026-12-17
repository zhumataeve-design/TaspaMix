using System.IO;
using System.Windows;
using System.Windows.Threading;
using static TaspaMix.Loc;

namespace TaspaMix;

public partial class App : Application
{
    public static bool Quitting, RestartRequested;
    AppModel model;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var urls = e.Args.Where(a => a.StartsWith("taspamix:", StringComparison.OrdinalIgnoreCase) || File.Exists(a) || Directory.Exists(a)).ToArray();
        // после смены языка старая копия ещё закрывается — подождать её
        if (!Remote.ClaimSingleInstance(urls, e.Args.Contains("--restarted") ? 8000 : 0)) { Shutdown(); return; }

        DispatcherUnhandledException += OnError;
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log(ex.ExceptionObject?.ToString());
        Theme.Apply(this);
        Remote.RegisterProtocol();

        var lic = LicenseStore.Shared;
        if (!lic.Unlocked && !ActivationWindow.Show(lic.TrialExpired)) { Shutdown(); return; }

        model = new AppModel();
        model.Video = new VideoController(model);
        model.Slides = new SlideShow(model);
        var win = new MainWindow(model);
        MainWindow = win;
        win.Show();
        model.Video.ShowOutput();
        win.Activate();
        Remote.StartServer(msg => Handle(msg, win));
        MidiInput.Shared.Message += b =>
        {
            var cmd = model.Settings.Midi.FirstOrDefault(kv => kv.Value.Status == b.Status && kv.Value.Channel == b.Channel && kv.Value.Number == b.Number).Key;
            if (cmd != null) model.Perform(cmd);
        };
        try { MidiInput.Shared.Start(); } catch { }
        foreach (var u in urls) Handle(u, win);
        WhatsNew.ShowIfNeeded();
    }

    void Handle(string msg, Window win)
    {
        if (msg == "show") { win.Activate(); if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal; return; }
        if (Remote.CommandId(msg) is string cmd) { model.Perform(cmd); return; }
        if (File.Exists(msg) || Directory.Exists(msg)) model.Import(new[] { msg });
    }

    void OnError(object s, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception.ToString());
        model?.SetStatus("⚠ " + e.Exception.Message);
        e.Handled = true;
    }

    static void Log(string text)
    {
        try { Directory.CreateDirectory(Store.Dir); File.AppendAllText(Path.Combine(Store.Dir, "errors.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}\r\n\r\n"); } catch { }
    }
}
