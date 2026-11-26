using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

public static class SystemInfo
{
    private static readonly ConcurrentDictionary<string, string> s_typeNames = new(StringComparer.OrdinalIgnoreCase);

    public static int WindowsBuild => Environment.OSVersion.Version.Build;

    public static bool IsWindows11 => WindowsBuild >= 22000;

    /// <summary>
    /// True when the process runs elevated. Explorer normally does not, and Windows (UIPI) then blocks
    /// drag and drop from Explorer into our windows.
    /// </summary>
    public static bool IsProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Windows "app mode" (Settings → Personalization → Colors).</summary>
    public static bool AppsUseLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
    }

    /// <summary>
    /// True when Explorer is set to show hidden items (View → Show → Hidden items). Items hidden by
    /// SimpleFences then still appear on the Desktop, dimmed.
    /// </summary>
    public static bool ExplorerShowsHiddenItems()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        return key?.GetValue("Hidden") is int value && value == 1;
    }

    /// <summary>
    /// Windows says the user should not be interrupted: a full-screen game or video, a presentation, quiet hours
    /// (Focus assist) or the screen is locked. Nothing optional is shown then.
    /// </summary>
    public static bool IsUserBusy()
    {
        const int AcceptsNotifications = 5; // QUNS_ACCEPTS_NOTIFICATIONS
        return SHQueryUserNotificationState(out int state) == 0 && state != AcceptsNotifications;
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>
    /// Gives the pages the app is not using back to Windows (they move to the standby list and come back on the next
    /// touch, cheaply). For a resident app that mostly waits, this keeps its footprint small for other programs.
    /// </summary>
    public static bool TrimWorkingSet()
    {
        // (SIZE_T)-1 for both limits = empty the working set (same as K32EmptyWorkingSet).
        return SetProcessWorkingSetSizeEx(GetCurrentProcess(), -1, -1, 0);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(IntPtr process, nint minimum, nint maximum, uint flags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    /// <summary>Tells Explorer that an item's attributes changed so the Desktop updates immediately.</summary>
    public static void NotifyItemChanged(string path)
    {
        const int ShcneAttributes = 0x00000800;
        const int ShcneUpdateItem = 0x00002000;
        const uint ShcnfPathW = 0x0005;
        IntPtr text = Marshal.StringToHGlobalUni(path);
        try
        {
            NativeMethods.SHChangeNotify(ShcneAttributes, ShcnfPathW, text, IntPtr.Zero);
            NativeMethods.SHChangeNotify(ShcneUpdateItem, ShcnfPathW, text, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    /// <summary>The Windows accent colour as 0xAARRGGBB, if set.</summary>
    public static uint? GetAccentColor()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
        if (key?.GetValue("AccentColor") is int abgr)
        {
            uint v = unchecked((uint)abgr);
            uint a = (v >> 24) & 0xFF, b = (v >> 16) & 0xFF, g = (v >> 8) & 0xFF, r = v & 0xFF;
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        return null;
    }

    /// <summary>Explorer's type name for a file extension (e.g. "Text Document"); no disk access.</summary>
    public static string GetTypeName(string extension, bool isDirectory)
    {
        string key = isDirectory ? "<dir>" : extension;
        return s_typeNames.GetOrAdd(key, static (k, dir) =>
        {
            var info = new SHFILEINFO();
            string probe = dir ? "folder" : "file" + k;
            uint attributes = dir ? Win32Const.FILE_ATTRIBUTE_DIRECTORY : Win32Const.FILE_ATTRIBUTE_NORMAL;
            NativeMethods.SHGetFileInfo(probe, attributes, ref info, Marshal.SizeOf<SHFILEINFO>(), Win32Const.SHGFI_TYPENAME | Win32Const.SHGFI_USEFILEATTRIBUTES);
            return string.IsNullOrEmpty(info.szTypeName) ? k.TrimStart('.').ToUpperInvariant() : info.szTypeName;
        }, isDirectory);
    }
}
