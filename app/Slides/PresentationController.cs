using static TaspaMix.Loc;

namespace TaspaMix;

/// Показ через установленный PowerPoint (COM)
public sealed class PresentationController
{
    dynamic app, pres;
    public bool Running => pres != null;

    public static bool PowerPointInstalled => Type.GetTypeFromProgID("PowerPoint.Application") != null;

    public string Start(string path)
    {
        try
        {
            var t = Type.GetTypeFromProgID("PowerPoint.Application");
            if (t == null) return L("Не найден PowerPoint или Keynote. Установи одно из приложений.").Replace(" или Keynote", "").Replace(" or Keynote", "");
            app ??= Activator.CreateInstance(t);
            pres = app.Presentations.Open(path, -1, 0, 0);
            pres.SlideShowSettings.Run();
            return L("Запускаю {0}…", "PowerPoint");
        }
        catch (Exception e) { pres = null; return L("Ошибка презентации: {0}", e.Message); }
    }

    dynamic View { get { try { return pres?.SlideShowWindow?.View; } catch { return null; } } }
    public void Next() { try { View?.Next(); } catch { } }
    public void Previous() { try { View?.Previous(); } catch { } }
    public void Black() { try { var v = View; if (v != null) v.State = v.State == 3 ? 1 : 3; } catch { } }
    public void Stop() { try { View?.Exit(); } catch { } pres = null; }
}
