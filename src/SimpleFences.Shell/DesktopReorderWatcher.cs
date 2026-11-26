using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>
/// Out-of-context WinEvent hook for z-order changes made by the process that owns the desktop (Explorer).
/// Needed because "Show desktop" (Win+D, the taskbar corner) pressed while the desktop is <em>already</em> the
/// foreground window (after Win+M, or after clicking the desktop) raises the desktop above the boxes without any
/// foreground change, so <see cref="ForegroundWatcher"/> alone never notices. Only Explorer's events are delivered,
/// but they still arrive when another program re-orders windows next to the desktop (seen on Windows 10 with a
/// second desktop tool running), so <see cref="DesktopLayerKeeper"/> treats such neighbours as fine and pauses the
/// events if corrections come in a burst.
/// </summary>
public sealed class DesktopReorderWatcher : IDisposable
{
    private readonly WinEventProc _callback;
    private IntPtr _hook;
    private uint _processId;

    public DesktopReorderWatcher()
    {
        _callback = OnWinEvent;
    }

    public event EventHandler? Reordered;

    public bool IsActive => _hook != IntPtr.Zero;

    /// <summary>Hooks the process that owns <paramref name="desktopHost"/>; re-hooks when Explorer was restarted.</summary>
    public void Watch(IntPtr desktopHost)
    {
        uint pid = 0;
        if (desktopHost != IntPtr.Zero)
        {
            NativeMethods.GetWindowThreadProcessId(desktopHost, out pid);
        }

        if (pid == _processId && (_hook != IntPtr.Zero || pid == 0))
        {
            return;
        }

        Unhook();
        _processId = pid;
        if (pid == 0)
        {
            return;
        }

        _hook = NativeMethods.SetWinEventHook(
            Win32Const.EVENT_OBJECT_REORDER, Win32Const.EVENT_OBJECT_REORDER, IntPtr.Zero, _callback, pid, 0,
            Win32Const.WINEVENT_OUTOFCONTEXT | Win32Const.WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero)
        {
            ShellLog.Warn("SetWinEventHook(EVENT_OBJECT_REORDER) failed; boxes may hide behind the desktop after Show desktop.");
        }
    }

    public void Dispose() => Unhook();

    private void Unhook()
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
            Reordered?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ShellLog.Warn("Desktop reorder handler failed.", ex);
        }
    }
}
