using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>
/// Out-of-context WinEvent hook for foreground changes. No DLL is loaded into other processes;
/// callbacks arrive through the creating thread's message loop. Events from our own process are skipped.
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private readonly WinEventProc _callback;
    private IntPtr _hook;

    public ForegroundWatcher()
    {
        _callback = OnWinEvent;
        _hook = NativeMethods.SetWinEventHook(
            Win32Const.EVENT_SYSTEM_FOREGROUND, Win32Const.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _callback, 0, 0,
            Win32Const.WINEVENT_OUTOFCONTEXT | Win32Const.WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero)
        {
            ShellLog.Warn("SetWinEventHook(EVENT_SYSTEM_FOREGROUND) failed; boxes may hide behind the desktop after Win+D.");
        }
    }

    public event EventHandler<IntPtr>? ForegroundChanged;

    public bool IsActive => _hook != IntPtr.Zero;

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            ForegroundChanged?.Invoke(this, hwnd);
        }
        catch (Exception ex)
        {
            ShellLog.Warn("Foreground change handler failed.", ex);
        }
    }
}
