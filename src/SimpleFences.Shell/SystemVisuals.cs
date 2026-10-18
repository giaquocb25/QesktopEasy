using System.Runtime.InteropServices;
using Microsoft.Win32;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;

namespace SimpleFences.Shell;

/// <summary>One monitor's wallpaper as Windows shows it.</summary>
public sealed record MonitorWallpaper(PixelRect Monitor, string? ImagePath, WallpaperPosition Position);

/// <summary>
/// Visual and power facts from Windows, read on demand (startup and change events). Nothing here polls:
/// changes arrive through SystemEvents (PowerModeChanged, UserPreferenceChanged).
/// </summary>
public static class SystemVisuals
{
    private const int SpiGetClientAreaAnimation = 0x1042;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    /// <summary>Settings → Personalization → Colors → Transparency effects.</summary>
    public static bool WindowsTransparencyEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("EnableTransparency") is not int value || value != 0;
    }

    /// <summary>Settings → Accessibility → Visual effects → Animation effects.</summary>
    public static bool WindowsAnimationsEnabled() =>
        !SystemParametersInfo(SpiGetClientAreaAnimation, 0, out int enabled, 0) || enabled != 0;

    public static (bool OnBattery, bool HasBattery) PowerStatus()
    {
        if (!GetSystemPowerStatus(out var status))
        {
            return (false, false);
        }

        bool hasBattery = status.BatteryFlag != 128 && status.BatteryFlag != 255; // 128 = no battery, 255 = unknown
        return (hasBattery && status.ACLineStatus == 0, hasBattery);
    }

    public static long TotalPhysicalMemory()
    {
        var info = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref info) ? (long)info.TotalPhys : 0;
    }

    public static HardwareProfile Hardware() =>
        new(Environment.ProcessorCount, TotalPhysicalMemory(), PowerStatus().HasBattery);

    /// <summary>
    /// Memory of this process the way Task Manager shows it ("private working set"); falls back to the private
    /// commit on Windows versions without that counter. Read on request only.
    /// </summary>
    public static long ProcessPrivateMemory()
    {
        var counters = new ProcessMemoryCounters { Size = (uint)Marshal.SizeOf<ProcessMemoryCounters>() };
        if (GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size))
        {
            return (long)counters.PrivateWorkingSetSize;
        }

        counters.Size = (uint)Marshal.OffsetOf<ProcessMemoryCounters>(nameof(ProcessMemoryCounters.PrivateWorkingSetSize));
        return GetProcessMemoryInfo(GetCurrentProcess(), ref counters, counters.Size) ? (long)counters.PrivateUsage : 0;
    }

    /// <summary>Rounded corners for a normal (non-layered) window on Windows 11; a no-op on Windows 10.</summary>
    public static void RoundCorners(IntPtr hwnd)
    {
        int preference = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    /// <summary>Wallpaper image and layout per monitor; an empty list when Windows does not tell (solid colour, errors).</summary>
    public static IReadOnlyList<MonitorWallpaper> Wallpapers()
    {
        var result = new List<MonitorWallpaper>();
        IDesktopWallpaper? wallpaper = null;
        try
        {
            wallpaper = (IDesktopWallpaper)new DesktopWallpaperClass();
            wallpaper.GetPosition(out var position);
            wallpaper.GetMonitorDevicePathCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                wallpaper.GetMonitorDevicePathAt(i, out string monitorId);
                if (wallpaper.GetMonitorRECT(monitorId, out var r) < 0)
                {
                    continue; // monitor not attached
                }

                wallpaper.GetWallpaper(monitorId, out string? path);
                result.Add(new MonitorWallpaper(PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom), ImageOrFallback(path), (WallpaperPosition)position));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            ShellLog.Warn("Wallpaper information is unavailable.", ex);
        }
        finally
        {
            if (wallpaper is not null)
            {
                Marshal.FinalReleaseComObject(wallpaper);
            }
        }

        return result;
    }

    /// <summary>
    /// Some wallpapers (Windows Spotlight, a slideshow image) have no path reported; Windows keeps the current
    /// image as "TranscodedWallpaper", which is used then.
    /// </summary>
    private static string? ImageOrFallback(string? path)
    {
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            return path;
        }

        string transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    /// <summary>PROCESS_MEMORY_COUNTERS_EX2 (the EX layout is the same up to <see cref="PrivateUsage"/>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCounters
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
        public nuint PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
    private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCounters counters, uint size);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(int action, int param, out int value, int winIni);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperClass
    {
    }

    /// <summary>Only the first methods are declared; the vtable order must match shobjidl_core.h.</summary>
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);

        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] out string? wallpaper);

        void GetMonitorDevicePathAt(uint monitorIndex, [MarshalAs(UnmanagedType.LPWStr)] out string monitorId);

        void GetMonitorDevicePathCount(out uint count);

        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId, out Rect displayRect);

        void SetBackgroundColor(uint color);

        void GetBackgroundColor(out uint color);

        void SetPosition(int position);

        void GetPosition(out int position);
    }
}
