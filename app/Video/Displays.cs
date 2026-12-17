using System.Runtime.InteropServices;
using System.Windows;

namespace TaspaMix;

public record DisplayInfo(string Id, string Name, Rect Bounds, bool Primary);

/// Список мониторов без WinForms
public static class Displays
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);

    public static List<DisplayInfo> All()
    {
        var list = new List<DisplayInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi))
                list.Add(new DisplayInfo(mi.szDevice, mi.szDevice.Replace(@"\\.\", ""), new Rect(mi.rcMonitor.L, mi.rcMonitor.T, mi.rcMonitor.R - mi.rcMonitor.L, mi.rcMonitor.B - mi.rcMonitor.T), (mi.dwFlags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// Экран для вывода: выбранный в настройках или первый не основной
    public static DisplayInfo Output(string id)
    {
        var all = All();
        if (id != null && all.FirstOrDefault(d => d.Id == id) is DisplayInfo chosen && !chosen.Primary) return chosen;
        return all.FirstOrDefault(d => !d.Primary);
    }
}
