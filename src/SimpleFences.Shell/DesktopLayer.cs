using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>
/// Keeps SimpleFences windows on the desktop layer: directly above the window that hosts the desktop
/// icons (SHELLDLL_DefView), below every application window. No parenting into Explorer, no injection.
/// See docs/adr/0001-desktop-integration.md.
/// </summary>
public static class DesktopLayer
{
    private const string DefViewClass = "SHELLDLL_DefView";

    /// <summary>
    /// The top-level window that contains SHELLDLL_DefView: Progman on Windows 11 24H2+ (and on older
    /// versions by default), or a WorkerW after a wallpaper application split the desktop.
    /// </summary>
    public static IntPtr FindDesktopHost()
    {
        IntPtr progman = NativeMethods.FindWindow("Progman", null);
        if (progman != IntPtr.Zero && FindDefView(progman) != IntPtr.Zero)
        {
            return progman;
        }

        IntPtr found = IntPtr.Zero;
        NativeMethods.EnumWindows(
            (hwnd, _) =>
            {
                if (FindDefView(hwnd) != IntPtr.Zero)
                {
                    found = hwnd;
                    return false;
                }

                return true;
            },
            IntPtr.Zero);

        return found != IntPtr.Zero ? found : progman;
    }

    public static IntPtr FindDefView(IntPtr host) =>
        host == IntPtr.Zero ? IntPtr.Zero : NativeMethods.FindWindowEx(host, IntPtr.Zero, DefViewClass, null);

    public static IntPtr FindDesktopListView()
    {
        IntPtr defView = FindDefView(FindDesktopHost());
        return defView == IntPtr.Zero ? IntPtr.Zero : NativeMethods.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }

    /// <summary>True for the window that becomes foreground when the user clicks the desktop or presses Win+D.</summary>
    public static bool IsDesktopWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        string cls = NativeMethods.GetClassName(hwnd);
        return cls == "Progman" || (cls == "WorkerW" && FindDefView(hwnd) != IntPtr.Zero);
    }

    /// <summary>Hides the window from the taskbar/Alt+Tab and stops clicks from activating it.</summary>
    public static void ApplyDesktopWindowStyle(IntPtr hwnd)
    {
        long ex = NativeMethods.GetExStyle(hwnd);
        ex |= Win32Const.WS_EX_TOOLWINDOW | Win32Const.WS_EX_NOACTIVATE;
        ex &= ~(Win32Const.WS_EX_APPWINDOW | Win32Const.WS_EX_TOPMOST);
        NativeMethods.SetExStyle(hwnd, ex);
        NativeMethods.SetWindowPos(
            hwnd, IntPtr.Zero, 0, 0, 0, 0,
            Win32Const.SWP_NOMOVE | Win32Const.SWP_NOSIZE | Win32Const.SWP_NOZORDER | Win32Const.SWP_NOACTIVATE | Win32Const.SWP_FRAMECHANGED);
    }

    /// <summary>Temporarily allows activation (needed only while the user types, e.g. renaming).</summary>
    public static void SetNoActivate(IntPtr hwnd, bool noActivate)
    {
        long ex = NativeMethods.GetExStyle(hwnd);
        ex = noActivate ? ex | Win32Const.WS_EX_NOACTIVATE : ex & ~Win32Const.WS_EX_NOACTIVATE;
        NativeMethods.SetExStyle(hwnd, ex);
    }

    /// <summary>
    /// Moves each window to sit directly above the desktop host. Uses SWP_NOSENDCHANGING so the
    /// windows' own z-order guard (<see cref="ProcessWindowMessage"/>) does not block it.
    /// </summary>
    public static bool PlaceAboveDesktop(IReadOnlyCollection<IntPtr> windows, IntPtr host = default)
    {
        if (host == IntPtr.Zero)
        {
            host = FindDesktopHost();
        }

        if (host == IntPtr.Zero || windows.Count == 0)
        {
            return false;
        }

        var own = new HashSet<IntPtr>(windows);
        bool ok = true;
        foreach (var hwnd in windows)
        {
            if (!NativeMethods.IsWindow(hwnd))
            {
                continue;
            }

            IntPtr insertAfter = FirstForeignWindowAbove(host, own);
            if (insertAfter != IntPtr.Zero && (NativeMethods.GetExStyle(insertAfter) & Win32Const.WS_EX_TOPMOST) != 0)
            {
                // The desktop has been raised to the top of the normal band (Win+D).
                insertAfter = Win32Const.HWND_TOP;
            }

            ok &= NativeMethods.SetWindowPos(
                hwnd, insertAfter == IntPtr.Zero ? Win32Const.HWND_TOP : insertAfter, 0, 0, 0, 0,
                Win32Const.SWP_NOMOVE | Win32Const.SWP_NOSIZE | Win32Const.SWP_NOACTIVATE | Win32Const.SWP_NOOWNERZORDER | Win32Const.SWP_NOSENDCHANGING);
        }

        return ok;
    }

    /// <summary>True when the first visible window below <paramref name="hwnd"/> (ignoring our own windows) is the desktop host.</summary>
    public static bool IsDirectlyAboveDesktop(IntPtr hwnd, IReadOnlyCollection<IntPtr> ownWindows, IntPtr host = default)
    {
        if (host == IntPtr.Zero)
        {
            host = FindDesktopHost();
        }

        var own = new HashSet<IntPtr>(ownWindows);
        for (IntPtr next = NativeMethods.GetWindow(hwnd, Win32Const.GW_HWNDNEXT); next != IntPtr.Zero; next = NativeMethods.GetWindow(next, Win32Const.GW_HWNDNEXT))
        {
            if (next == host)
            {
                return true;
            }

            if (own.Contains(next) || !NativeMethods.IsWindowVisible(next) || IsZeroSized(next) || IsDesktopLayerPeer(next))
            {
                continue;
            }

            return false;
        }

        return false;
    }

    /// <summary>
    /// A window of another program that also lives on the desktop layer (another box or widget tool, a Rainmeter
    /// skin…): a tool window that is not topmost. Sharing the layer with it is fine; insisting on being *directly*
    /// above the desktop would make both programs re-order each other endlessly (thousands of times a second).
    /// Ordinary application windows are never tool windows, so a window covering the boxes is still detected.
    /// </summary>
    private static bool IsDesktopLayerPeer(IntPtr hwnd)
    {
        long ex = NativeMethods.GetExStyle(hwnd);
        return (ex & Win32Const.WS_EX_TOOLWINDOW) != 0 && (ex & Win32Const.WS_EX_TOPMOST) == 0;
    }

    /// <summary>True when <paramref name="upper"/> is above <paramref name="lower"/> in z-order.</summary>
    public static bool IsAbove(IntPtr upper, IntPtr lower)
    {
        for (IntPtr next = NativeMethods.GetWindow(upper, Win32Const.GW_HWNDNEXT); next != IntPtr.Zero; next = NativeMethods.GetWindow(next, Win32Const.GW_HWNDNEXT))
        {
            if (next == lower)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Window-procedure hook for box windows: never activate on click, and ignore z-order changes that
    /// SimpleFences did not request (activation, other programs). Returns a value when handled.
    /// </summary>
    public static IntPtr? ProcessWindowMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Win32Const.WM_MOUSEACTIVATE:
                return new IntPtr(Win32Const.MA_NOACTIVATE);

            case Win32Const.WM_WINDOWPOSCHANGING:
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((pos.flags & Win32Const.SWP_NOZORDER) == 0)
                {
                    pos.flags |= Win32Const.SWP_NOZORDER;
                    Marshal.StructureToPtr(pos, lParam, false);
                }

                return null; // let WPF continue its own processing
        }

        return null;
    }

    public static RECT GetWindowRect(IntPtr hwnd)
    {
        NativeMethods.GetWindowRect(hwnd, out var rect);
        return rect;
    }

    /// <summary>Moves/resizes in physical pixels without touching z-order or activation.</summary>
    public static bool SetBounds(IntPtr hwnd, int x, int y, int width, int height) =>
        NativeMethods.SetWindowPos(
            hwnd, IntPtr.Zero, x, y, width, height,
            Win32Const.SWP_NOZORDER | Win32Const.SWP_NOACTIVATE | Win32Const.SWP_NOOWNERZORDER);

    public static POINT GetCursorPosition()
    {
        NativeMethods.GetCursorPos(out var point);
        return point;
    }

    public static IntPtr GetForegroundWindow() => NativeMethods.GetForegroundWindow();

    /// <summary>The top-level window under a screen point (physical pixels).</summary>
    public static IntPtr TopLevelWindowFromPoint(POINT point)
    {
        IntPtr hwnd = NativeMethods.WindowFromPoint(point);
        return hwnd == IntPtr.Zero ? IntPtr.Zero : NativeMethods.GetAncestor(hwnd, 2 /* GA_ROOT */);
    }

    public static bool BringToForeground(IntPtr hwnd) => NativeMethods.SetForegroundWindow(hwnd);

    /// <summary>
    /// Passes this process's right to set the foreground window on to another process (used by a second
    /// launch before forwarding "create box here" to the running instance, which then shows the rename box).
    /// </summary>
    public static void AllowOtherProcessToTakeForeground() => NativeMethods.AllowSetForegroundWindow(-1);

    public static string GetClassName(IntPtr hwnd) => NativeMethods.GetClassName(hwnd);

    public static uint GetDpi(IntPtr hwnd)
    {
        try
        {
            uint dpi = NativeMethods.GetDpiForWindow(hwnd);
            return dpi == 0 ? 96 : dpi;
        }
        catch (EntryPointNotFoundException)
        {
            return 96;
        }
    }

    /// <summary>True if the virtual key is currently held down (works even though box windows have no keyboard focus).</summary>
    public static bool IsKeyDown(int virtualKey) => NativeMethods.GetAsyncKeyState(virtualKey) < 0;

    private static IntPtr FirstForeignWindowAbove(IntPtr host, HashSet<IntPtr> own)
    {
        for (IntPtr prev = NativeMethods.GetWindow(host, Win32Const.GW_HWNDPREV); prev != IntPtr.Zero; prev = NativeMethods.GetWindow(prev, Win32Const.GW_HWNDPREV))
        {
            if (!own.Contains(prev))
            {
                return prev;
            }
        }

        return IntPtr.Zero;
    }

    private static bool IsZeroSized(IntPtr hwnd)
    {
        NativeMethods.GetWindowRect(hwnd, out var r);
        return r.Width <= 0 || r.Height <= 0;
    }
}
