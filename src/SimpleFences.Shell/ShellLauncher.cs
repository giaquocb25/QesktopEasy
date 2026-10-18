using System.ComponentModel;
using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

public readonly record struct ShellResult(bool Success, int Win32Error, string? Message)
{
    /// <summary>The user cancelled (for example declined a UAC prompt). Not an error worth reporting.</summary>
    public bool Cancelled => Win32Error == 1223;

    public static ShellResult Ok => new(true, 0, null);

    public static ShellResult FromLastError()
    {
        int error = Marshal.GetLastWin32Error();
        return new ShellResult(false, error, new Win32Exception(error).Message);
    }
}

/// <summary>Opens items exactly like a double-click in Explorer (default verb, shortcuts resolved by the shell).</summary>
public static class ShellLauncher
{
    private const int AsfwAny = -1;

    public static ShellResult Open(string path, IntPtr ownerHwnd = default, string? verb = null)
    {
        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = Win32Const.SEE_MASK_INVOKEIDLIST | Win32Const.SEE_MASK_FLAG_LOG_USAGE | Win32Const.SEE_MASK_UNICODE,
            hwnd = ownerHwnd,
            lpVerb = verb,
            lpFile = path,
            lpDirectory = SafeDirectory(path),
            nShow = Win32Const.SW_SHOWNORMAL,
        };

        // Box windows never take activation, so explicitly let the launched program come to the foreground.
        NativeMethods.AllowSetForegroundWindow(AsfwAny);
        return NativeMethods.ShellExecuteEx(ref info) ? ShellResult.Ok : ShellResult.FromLastError();
    }

    /// <summary>Opens an Explorer window with the item selected.</summary>
    public static ShellResult ShowInExplorer(string path)
    {
        if (NativeMethods.SHParseDisplayName(path, IntPtr.Zero, out IntPtr pidl, 0, out _) < 0 || pidl == IntPtr.Zero)
        {
            return new ShellResult(false, 2, "Item not found.");
        }

        try
        {
            NativeMethods.AllowSetForegroundWindow(AsfwAny);
            int hr = SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0);
            return hr >= 0 ? ShellResult.Ok : new ShellResult(false, hr, Marshal.GetExceptionForHR(hr)?.Message);
        }
        finally
        {
            NativeMethods.CoTaskMemFree(pidl);
        }
    }

    /// <summary>
    /// Starts a program elevated (UAC prompt) and waits for it. Returns its exit code, or null when the user
    /// declined the prompt, it could not start, or it did not finish in time.
    /// </summary>
    public static int? RunElevatedAndWait(string exePath, string arguments, TimeSpan timeout)
    {
        const uint SeeMaskNoCloseProcess = 0x00000040;
        var info = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
            fMask = SeeMaskNoCloseProcess,
            lpVerb = "runas",
            lpFile = exePath,
            lpParameters = arguments,
            nShow = Win32Const.SW_HIDE,
        };

        if (!NativeMethods.ShellExecuteEx(ref info) || info.hProcess == IntPtr.Zero)
        {
            ShellLog.Warn($"Elevated start declined or failed (error {Marshal.GetLastWin32Error()}).");
            return null;
        }

        try
        {
            if (WaitForSingleObject(info.hProcess, (uint)timeout.TotalMilliseconds) != 0)
            {
                ShellLog.Warn("Elevated helper did not finish in time.");
                return null;
            }

            return GetExitCodeProcess(info.hProcess, out uint code) ? (int)code : null;
        }
        finally
        {
            NativeMethods.CloseHandle(info.hProcess);
        }
    }

    /// <summary>Opens a folder in Explorer.</summary>
    public static ShellResult OpenFolder(string folder) => Open(folder, verb: null);

    private static string? SafeDirectory(string path)
    {
        try
        {
            return Path.GetDirectoryName(path);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
}
