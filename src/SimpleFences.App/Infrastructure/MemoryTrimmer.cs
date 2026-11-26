using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Shell;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// Keeps the resident footprint small. Most of the time the app only waits (boxes on the Desktop, tray icon), but
/// startup and windows such as Settings or the converter leave memory behind. A while after the app goes quiet
/// again, garbage is collected once and unused pages are handed back to Windows. Event driven: no polling timer.
/// </summary>
public sealed class MemoryTrimmer : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly Func<bool> _canTrim;
    private bool _disposed;

    /// <param name="canTrim">False while trimming would hurt (a screen recording is running): the trim waits.</param>
    public MemoryTrimmer(Dispatcher dispatcher, TimeSpan delay, Func<bool> canTrim)
    {
        _canTrim = canTrim;
        _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, dispatcher) { Interval = delay };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            if (_disposed)
            {
                return;
            }

            if (_canTrim())
            {
                Trim();
            }
            else
            {
                _timer.Start();
            }
        };

        // Any window closing (Settings, converter, dialogs, editors…) is a good moment: its objects are garbage now.
        // (Class handlers cannot be removed, hence the _disposed checks.)
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.UnloadedEvent, new RoutedEventHandler((_, _) => Schedule()));
    }

    /// <summary>Trims after the delay; asking again restarts the wait (several windows closing = one trim).</summary>
    public void Schedule()
    {
        if (_disposed)
        {
            return;
        }

        _timer.Stop();
        _timer.Start();
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
    }

    private static void Trim()
    {
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            long before = process.WorkingSet64;
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            bool trimmed = SystemInfo.TrimWorkingSet();
            process.Refresh();
            Log.Info(trimmed
                ? $"Memory trimmed: working set {before / 1048576.0:0.0} → {process.WorkingSet64 / 1048576.0:0.0} MB, managed heap {GC.GetGCMemoryInfo().HeapSizeBytes / 1048576.0:0.0} MB."
                : "Working set could not be trimmed.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Memory trim failed.", ex);
        }
    }
}
