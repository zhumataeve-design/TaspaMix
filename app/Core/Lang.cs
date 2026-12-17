using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace TaspaMix;

/// Языки интерфейса: русский (исходный текст в коде), казахский, английский.
/// Переводы — Resources/i18n/kk.json и en.json (общие с Mac-версией): ключ — русская строка, {0} {1} — подстановки.
public enum AppLanguage { ru, kk, en }

public static class Lang
{
    public static readonly AppLanguage Current = Detect();
    static Dictionary<string, string> table;

    public static string Title(AppLanguage l) => l switch { AppLanguage.kk => "Қазақша", AppLanguage.en => "English", _ => "Русский" };

    static AppLanguage Detect()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--lang");
        if (i >= 0 && i + 1 < args.Length && Enum.TryParse<AppLanguage>(args[i + 1], out var a)) return a;
        var saved = Store.ReadSetting("language");
        if (saved != null && Enum.TryParse<AppLanguage>(saved, out var s)) return s;
        var ui = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        if (ui == "kk") return AppLanguage.kk;
        if (ui == "en") return AppLanguage.en;
        return AppLanguage.ru;
    }

    public static Dictionary<string, string> Table
    {
        get
        {
            if (table != null) return table;
            table = new();
            if (Current == AppLanguage.ru) return table;
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Resources", "i18n", Current + ".json");
                table = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
            }
            catch { }
            return table;
        }
    }

    /// Сохранить язык и перезапустить программу
    public static void SwitchTo(AppLanguage lang)
    {
        if (lang == Current) return;
        Store.WriteSetting("language", lang.ToString());
        string title = lang == AppLanguage.kk ? "Тіл ауыстырылды" : lang == AppLanguage.en ? "Language changed" : "Язык изменён";
        string text = lang == AppLanguage.kk ? "Жаңа тіл бағдарламаны қайта іске қосқаннан кейін қолданылады.\n\nҚазір қайта іске қосу керек пе?"
            : lang == AppLanguage.en ? "The new language applies after the program restarts.\n\nRestart now?"
            : "Новый язык включится после перезапуска программы.\n\nПерезапустить сейчас?";
        if (MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;
        App.RestartRequested = true;
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, Arguments = "--restarted" }); } catch { }
        Application.Current.Shutdown();
    }
}

public static class Loc
{
    /// Перевод строки интерфейса. Русский текст — ключ; {0}, {1}… заменяются аргументами.
    public static string L(string s, params object[] args)
    {
        var t = Lang.Table.TryGetValue(s, out var v) ? v : s;
        for (int i = 0; i < args.Length; i++) t = t.Replace("{" + i + "}", args[i]?.ToString() ?? "");
        return t;
    }

    /// Mac-строки с горячими клавишами ⌘ → Ctrl
    public static string K(string s, params object[] args) => L(s, args).Replace("⌘←", "Ctrl+←").Replace("⌘→", "Ctrl+→")
        .Replace("⌘?", "F1").Replace("⌘,", "Ctrl+,").Replace("Finder", Lang.Current == AppLanguage.ru ? "Проводник" : "Explorer")
        .Replace("brew install ffmpeg", "winget install ffmpeg");
}
