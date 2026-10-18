using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>Window helpers for the screenshot and recording tool.</summary>
public static class CaptureWindows
{
    private const uint WdaExcludeFromCapture = 0x11; // Windows 10 2004+

    /// <summary>The window stays visible to the user but is left out of screenshots and recordings (the recording indicator).</summary>
    public static bool ExcludeFromCapture(IntPtr hwnd) => SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture);

    /// <summary>
    /// A window of another program that "capture the active window" can use: visible, not minimised, and not the
    /// taskbar, the desktop, the Start menu or a window of this app.
    /// </summary>
    public static bool IsAppWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint processId);
        if (processId == (uint)Environment.ProcessId)
        {
            return false;
        }

        return NativeMethods.GetClassName(hwnd) is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW"
            or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" or "Windows.UI.Core.CoreWindow" or "");
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
}
