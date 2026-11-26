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

    // Safety net: if the boxes have to be re-anchored this often, something else keeps moving windows next to the
    // desktop (another desktop tool fighting for the same spot). Explorer's reorder events are then ignored for a
    // while instead of answering each one, which would keep both programs busy. Foreground changes still count.
    private const int BurstWindowMs = 2000;
    private const int BurstLimit = 20;
    private const int QuietMs = 10_000;
    private static readonly UIntPtr TimerId = new(0x5F01);

    private readonly MessageWindow _window;
    private readonly Func<IReadOnlyCollection<IntPtr>> _getWindows;
    private readonly ForegroundWatcher _watcher;
    private readonly DesktopReorderWatcher _reorder = new();
    private int _ticksLeft;
    private bool _timerRunning;
    private long _burstStart;
    private int _burstCount;
    private long _quietUntil;

    public DesktopLayerKeeper(MessageWindow window, Func<IReadOnlyCollection<IntPtr>> getWindows)
    {
        _window = window;
        _getWindows = getWindows;
        _window.Message += OnMessage;
        _watcher = new ForegroundWatcher();
        _watcher.ForegroundChanged += OnForegroundChanged;
        _reorder.Reordered += OnDesktopReordered;
        _reorder.Watch(DesktopLayer.FindDesktopHost());
    }

    /// <summary>Raised on every foreground change of another process (after the box positions are corrected).</summary>
    public event EventHandler<IntPtr>? ForegroundChanged;

    public bool IsHookActive => _watcher.IsActive;

    /// <summary>Number of times the windows had to be re-anchored (diagnostics).</summary>
    public int CorrectionCount { get; private set; }

    /// <summary>Foreground changes observed (diagnostics).</summary>
    public int ForegroundEventCount { get; private set; }

    /// <summary>Z-order changes made by Explorer (diagnostics).</summary>
    public int ReorderEventCount { get; private set; }

    /// <summary>Settle timer ticks executed (diagnostics: shows the timer stops when idle).</summary>
    public int TimerTickCount { get; private set; }

    /// <summary>Times the reorder events were paused because corrections came too fast (diagnostics).</summary>
    public int ThrottleCount { get; private set; }

    /// <summary>Re-anchors immediately if any window drifted from the desktop layer.</summary>
    public void EnsureNow()
    {
        var windows = _getWindows();
        if (windows.Count == 0)
        {
            return;
        }

        IntPtr host = DesktopLayer.FindDesktopHost();
        _reorder.Watch(host); // Explorer may have been restarted
        foreach (var hwnd in windows)
        {
            if (!DesktopLayer.IsDirectlyAboveDesktop(hwnd, windows, host))
            {
                DesktopLayer.PlaceAboveDesktop(windows, host);
                CorrectionCount++;
                CountCorrection();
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
        _reorder.Reordered -= OnDesktopReordered;
        _reorder.Dispose();
        StopTimer();
        _window.Message -= OnMessage;
    }

    private void OnForegroundChanged(object? sender, IntPtr foreground)
    {
        ForegroundEventCount++;
        Settle();
        ForegroundChanged?.Invoke(this, foreground);
    }

    // Show desktop while the desktop already has the focus: Explorer raises it without a foreground change.
    private void OnDesktopReordered(object? sender, EventArgs e)
    {
        ReorderEventCount++;
        if (Environment.TickCount64 < _quietUntil)
        {
            return;
        }

        Settle();
    }

    private void CountCorrection()
    {
        long now = Environment.TickCount64;
        if (now - _burstStart > BurstWindowMs)
        {
            _burstStart = now;
            _burstCount = 0;
        }

        if (++_burstCount > BurstLimit && now >= _quietUntil)
        {
            _quietUntil = now + QuietMs;
            _burstCount = 0;
            ThrottleCount++;
            if (ThrottleCount <= 3)
            {
                ShellLog.Warn($"Boxes were re-anchored {BurstLimit} times in {BurstWindowMs / 1000} s: another program keeps moving windows next to the desktop. Desktop reorder events are paused for {QuietMs / 1000} s.");
            }
        }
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
