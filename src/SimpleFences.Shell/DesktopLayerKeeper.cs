using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>
/// Keeps box windows directly above the desktop host when the foreground window changes.
/// Explorer raises/lowers the desktop (Win+D, "Show desktop") slightly *after* the foreground event,
/// so after each event the position is re-checked for a short settle period (12 × 100 ms) and then
/// the timer stops. Nothing runs while the foreground does not change.
/// </summary>
public sealed class DesktopLayerKeeper : IDisposable
{
    private const int TickMs = 100;
    private const int SettleTicks = 12;
    private static readonly UIntPtr TimerId = new(0x5F01);

    private readonly MessageWindow _window;
    private readonly Func<IReadOnlyCollection<IntPtr>> _getWindows;
    private readonly ForegroundWatcher _watcher;
    private int _ticksLeft;
    private bool _timerRunning;

    public DesktopLayerKeeper(MessageWindow window, Func<IReadOnlyCollection<IntPtr>> getWindows)
    {
        _window = window;
        _getWindows = getWindows;
        _window.Message += OnMessage;
        _watcher = new ForegroundWatcher();
        _watcher.ForegroundChanged += OnForegroundChanged;
    }

    /// <summary>Raised on every foreground change of another process (after the box positions are corrected).</summary>
    public event EventHandler<IntPtr>? ForegroundChanged;

    public bool IsHookActive => _watcher.IsActive;

    /// <summary>Number of times the windows had to be re-anchored (diagnostics).</summary>
    public int CorrectionCount { get; private set; }

    /// <summary>Foreground changes observed (diagnostics).</summary>
    public int ForegroundEventCount { get; private set; }

    /// <summary>Settle timer ticks executed (diagnostics: shows the timer stops when idle).</summary>
    public int TimerTickCount { get; private set; }

    /// <summary>Re-anchors immediately if any window drifted from the desktop layer.</summary>
    public void EnsureNow()
    {
        var windows = _getWindows();
        if (windows.Count == 0)
        {
            return;
        }

        IntPtr host = DesktopLayer.FindDesktopHost();
        foreach (var hwnd in windows)
        {
            if (!DesktopLayer.IsDirectlyAboveDesktop(hwnd, windows, host))
            {
                DesktopLayer.PlaceAboveDesktop(windows, host);
                CorrectionCount++;
                return;
            }
        }
    }

    /// <summary>Re-anchors now and keeps checking for a short time (use after Explorer restarts, display changes, resume).</summary>
    public void Settle()
    {
        EnsureNow();
        _ticksLeft = SettleTicks;
        if (!_timerRunning)
        {
            _timerRunning = NativeMethods.SetTimer(_window.Handle, TimerId, TickMs, IntPtr.Zero) != UIntPtr.Zero;
        }
    }

    public void Dispose()
    {
        _watcher.ForegroundChanged -= OnForegroundChanged;
        _watcher.Dispose();
        StopTimer();
        _window.Message -= OnMessage;
    }

    private void OnForegroundChanged(object? sender, IntPtr foreground)
    {
        ForegroundEventCount++;
        Settle();
        ForegroundChanged?.Invoke(this, foreground);
    }

    private IntPtr? OnMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != Win32Const.WM_TIMER || (UIntPtr)(ulong)wParam.ToInt64() != TimerId)
        {
            return null;
        }

        TimerTickCount++;
        EnsureNow();
        if (--_ticksLeft <= 0)
        {
            StopTimer();
        }

        return IntPtr.Zero;
    }

    private void StopTimer()
    {
        if (_timerRunning)
        {
            NativeMethods.KillTimer(_window.Handle, TimerId);
            _timerRunning = false;
        }
    }
}
