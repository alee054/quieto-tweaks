using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Quieto;

/// <summary>Uso di CPU e RAM letto da Windows (sola lettura, niente servizi o driver).</summary>
public static class LiveStats
{
    [StructLayout(LayoutKind.Sequential)]
    struct FileTime { public uint Low, High; public long Value => ((long)High << 32) | Low; }

    [StructLayout(LayoutKind.Sequential)]
    struct MemStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);

    static long _idle, _total;

    /// <summary>Percentuale CPU dall'ultima chiamata (0–100).</summary>
    public static double Cpu()
    {
        if (!GetSystemTimes(out var i, out var k, out var u)) return 0;
        long idle = i.Value, total = k.Value + u.Value; // kernel include già l'idle
        long di = idle - _idle, dt = total - _total;
        _idle = idle; _total = total;
        return dt <= 0 ? 0 : Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
    }

    public static (double Percent, double UsedGb, double TotalGb) Ram()
    {
        var m = new MemStatus { Length = (uint)Marshal.SizeOf<MemStatus>() };
        if (!GlobalMemoryStatusEx(ref m)) return (0, 0, 0);
        const double gb = 1024.0 * 1024 * 1024;
        return (m.Load, (m.TotalPhys - m.AvailPhys) / gb, m.TotalPhys / gb);
    }

    public static string CpuName()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "Processore";
        }
        catch { return "Processore"; }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Barra del titolo scura (Windows 10 20H1+ / 11). Se non è supportata non succede niente.</summary>
    public static void DarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref on, 4);
        int color = 0x0013100D; // COLORREF 0x00BBGGRR → #0D1013
        DwmSetWindowAttribute(hwnd, 35, ref color, 4); // solo Windows 11
    }
}
