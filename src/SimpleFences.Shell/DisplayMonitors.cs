using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>A monitor in physical pixels (the process is Per-Monitor V2 DPI aware). <paramref name="Handle"/> is its HMONITOR.</summary>
public sealed record MonitorInfo(RECT Bounds, RECT WorkArea, bool IsPrimary, string DeviceName, uint Dpi, IntPtr Handle = default);

public static class DisplayMonitors
{
    private const uint MonitorInfoPrimary = 1;
    private const int MdtEffectiveDpi = 0;

    public static IReadOnlyList<MonitorInfo> GetAll()
    {
        var result = new List<MonitorInfo>();
        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero, IntPtr.Zero,
            (IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data) =>
            {
                var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>(), szDevice = string.Empty };
                if (NativeMethods.GetMonitorInfo(monitor, ref info))
                {
                    uint dpi = 96;
                    try
                    {
                        if (NativeMethods.GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint dpiX, out _) == 0 && dpiX > 0)
                        {
                            dpi = dpiX;
                        }
                    }
                    catch (EntryPointNotFoundException)
                    {
                        // Pre-8.1 Windows; not supported anyway.
                    }

                    result.Add(new MonitorInfo(info.rcMonitor, info.rcWork, (info.dwFlags & MonitorInfoPrimary) != 0, info.szDevice, dpi, monitor));
                }

                return true;
            },
            IntPtr.Zero);

        return result;
    }
}
