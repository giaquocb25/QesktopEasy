using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.Views;
using SimpleFences.Capture;
using SimpleFences.Core.Capture;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Geometry;
using SimpleFences.Shell;

namespace SimpleFences.App.Services;

/// <summary>
/// Screenshots and screen recordings, started only by the user (tray, Quick Actions or a shortcut they chose).
/// Pictures and videos stay on this PC: nothing is uploaded. Recording never starts by itself, never records sound,
/// always shows the red indicator, and stops at the chosen limit (3 minutes at most).
/// </summary>
public sealed class CaptureService : IDisposable
{
    private static readonly TimeSpan MenuFadeDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(500);
    private const int CountdownSeconds = 3;

    private readonly AppServices _s;
    private readonly DispatcherTimer _tick;
    private bool? _supported;
    private bool _busy;
    private IntPtr _lastAppWindow;

    private RecordingIndicatorWindow? _indicator;
    private ScreenRecorder? _recorder;
    private Task<RecordingResult>? _recording;
    private MonitorInfo? _recordMonitor;
    private TimeSpan _limit;
    private bool _recordCursor;
    private int _countdown;

    public CaptureService(AppServices s, Dispatcher dispatcher)
    {
        _s = s;
        _tick = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _tick.Tick += OnTick;
        if (s.Keeper is { } keeper)
        {
            // "Capture the active window" from the tray: the tray menu itself is in front at that moment, so the
            // last window of another program the user worked in is remembered (the handle only, nothing else).
            keeper.ForegroundChanged += (_, hwnd) =>
            {
                if (CaptureWindows.IsAppWindow(hwnd))
                {
                    _lastAppWindow = hwnd;
                }
            };
        }
    }

    /// <summary>Recording started, stopped or finished (tray tooltip and menu follow).</summary>
    public event Action? StateChanged;

    /// <summary>Counting down or recording: the red indicator is on screen.</summary>
    public bool IsRecording => _indicator is not null;

    public bool IsSupported => _supported ??= ScreenCapture.IsSupported();

    public string ScreenshotFolder => ResolveFolder(_s.Config.Settings.ScreenshotFolder, Environment.SpecialFolder.MyPictures);

    public string VideoFolder => ResolveFolder(_s.Config.Settings.VideoFolder, Environment.SpecialFolder.MyVideos);

    // ---- Screenshots ---------------------------------------------------------------------

    /// <summary>Drag a rectangle with the mouse; Enter takes the whole monitor under the mouse, Esc cancels.</summary>
    public async void ScreenshotRegion()
    {
        if (!BeginCapture())
        {
            return;
        }

        try
        {
            var overlay = new DrawBoxOverlay(Loc.T("Capture_RegionHint"), 4, 4, wholeMonitorOnEnter: true);
            if (overlay.ShowDialog() != true || overlay.Result is not { } selection)
            {
                return;
            }

            await Task.Delay(MenuFadeDelay); // the overlay must be gone from the screen picture
            var monitors = DisplayMonitors.GetAll();
            var bounds = monitors.Select(m => ScreenInfo.ToPixelRect(m.Bounds)).ToList();
            int index = CaptureMath.PickMonitor(selection, bounds);
            if (index < 0 || CaptureMath.RegionInMonitor(selection, bounds[index]) is not { } region)
            {
                return;
            }

            // A rectangle across two monitors keeps the part on the monitor holding most of it.
            var crop = new CaptureRegion(region.X, region.Y, region.Width, region.Height);
            await SaveScreenshotAsync((path, jpeg) => ScreenCapture.SaveMonitorAsync(monitors[index].Handle, path, crop, false, jpeg), "region");
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>The whole monitor: <paramref name="index"/> in <see cref="DisplayMonitors.GetAll"/>, or the one under the mouse.</summary>
    public async void ScreenshotMonitor(int? index = null)
    {
        if (!BeginCapture())
        {
            return;
        }

        try
        {
            await Task.Delay(MenuFadeDelay); // the tray menu or Quick Actions panel closes first
            var monitors = DisplayMonitors.GetAll();
            var monitor = index is { } i && i >= 0 && i < monitors.Count ? monitors[i] : MonitorUnderCursor(monitors);
            await SaveScreenshotAsync((path, jpeg) => ScreenCapture.SaveMonitorAsync(monitor.Handle, path, null, false, jpeg), "monitor");
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>The window in front (or, from the tray menu, the window used just before).</summary>
    public async void ScreenshotActiveWindow()
    {
        var foreground = DesktopLayer.GetForegroundWindow();
        var window = CaptureWindows.IsAppWindow(foreground) ? foreground
            : CaptureWindows.IsAppWindow(_lastAppWindow) ? _lastAppWindow : IntPtr.Zero;
        if (window == IntPtr.Zero)
        {
            _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.T("Capture_NoWindow"));
            return;
        }

        if (!BeginCapture())
        {
            return;
        }

        try
        {
            await Task.Delay(MenuFadeDelay);
            await SaveScreenshotAsync((path, jpeg) => ScreenCapture.SaveWindowAsync(window, path, null, jpeg), "window");
        }
        finally
        {
            _busy = false;
        }
    }

    public void OpenScreenshotFolder() => OpenFolder(ScreenshotFolder);

    public void OpenVideoFolder() => OpenFolder(VideoFolder);

    private bool BeginCapture()
    {
        if (_busy)
        {
            return false;
        }

        if (!IsSupported)
        {
            MessageDialog.Info(Loc.T("App_Name"), Loc.T("Capture_NotSupported"));
            return false;
        }

        _busy = true;
        return true;
    }

    private async Task SaveScreenshotAsync(Func<string, bool, Task> capture, string kind)
    {
        var settings = _s.Config.Settings;
        bool jpeg = settings.ScreenshotFormat == ScreenshotFormat.Jpeg;
        string folder = ScreenshotFolder;
        string path = CaptureMath.NextFreePath(folder, Loc.T("Capture_ScreenshotPrefix"), jpeg ? ".jpg" : ".png", DateTime.Now, settings.TimestampFileNames, File.Exists);
        var clock = Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(folder);
            await capture(path, jpeg);
            bool copied = settings.ScreenshotToClipboard && CopyImageToClipboard(path);
            Log.Info($"Screenshot ({kind}, {(jpeg ? "JPEG" : "PNG")}) saved in {clock.ElapsedMilliseconds} ms: {new FileInfo(path).Length} bytes{(copied ? ", copied to the clipboard" : string.Empty)}.");
            _s.Tray?.ShowNotification(Loc.T("Capture_ScreenshotSaved"),
                Loc.F(copied ? "Capture_SavedCopied" : "Capture_SavedIn", Path.GetFileName(path), folder),
                onClick: () => ShowInExplorer(path));
        }
        catch (Exception ex) when (IsCaptureFailure(ex))
        {
            Log.Error($"Screenshot ({kind}) failed.", ex);
            _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Capture_ScreenshotFailed", ex.Message), warning: true);
        }
    }

    private bool CopyImageToClipboard(string path)
    {
        if (_s.Environment.IsSandbox)
        {
            Log.Info("Sandbox: the screenshot is not put on the clipboard.");
            return false;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // the file is not kept open
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            Clipboard.SetImage(image);
            return true;
        }
        catch (Exception ex) when (ex is COMException or ExternalException or IOException or NotSupportedException)
        {
            Log.Warn("The clipboard is busy; the screenshot was only saved.", ex);
            return false;
        }
    }

    // ---- Recording -----------------------------------------------------------------------

    public void ToggleRecording(Window? owner = null)
    {
        if (IsRecording)
        {
            StopRecording();
        }
        else
        {
            StartRecording(owner);
        }
    }

    /// <summary>Asks for the monitor, the length and the mouse pointer, then counts down 3 seconds and records.</summary>
    public void StartRecording(Window? owner = null)
    {
        if (IsRecording || !BeginCapture())
        {
            return;
        }

        try
        {
            var monitors = DisplayMonitors.GetAll();
            var settings = _s.Config.Settings;
            var dialog = new RecordingOptionsWindow(monitors, IndexOf(monitors, MonitorUnderCursor(monitors)), settings.RecordingLimitSeconds, settings.RecordCursor, VideoFolder)
            {
                Owner = owner,
            };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            if (settings.RecordingLimitSeconds != dialog.ResultLimitSeconds || settings.RecordCursor != dialog.ResultCursor)
            {
                settings.RecordingLimitSeconds = dialog.ResultLimitSeconds; // remembered for next time
                settings.RecordCursor = dialog.ResultCursor;
                _s.Saver.Request();
            }

            _recordMonitor = monitors[Math.Clamp(dialog.ResultMonitor, 0, monitors.Count - 1)];
            _limit = TimeSpan.FromSeconds(CaptureMath.NormalizeLimit(dialog.ResultLimitSeconds));
            _recordCursor = dialog.ResultCursor;
            _countdown = CountdownSeconds;
            _indicator = new RecordingIndicatorWindow(_recordMonitor);
            _indicator.StopRequested += StopRecording;
            _indicator.ShowCountdown(_countdown);
            _indicator.Show();
            _tick.Interval = TimeSpan.FromSeconds(1);
            _tick.Start();
            StateChanged?.Invoke();
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Stops now (the video so far is kept); during the countdown it cancels.</summary>
    public void StopRecording()
    {
        if (_indicator is not { } indicator)
        {
            return;
        }

        if (_recorder is null)
        {
            Log.Info("Recording cancelled during the countdown.");
            EndRecording();
            return;
        }

        indicator.ShowFinishing();
        _recorder.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_recorder is { } recorder)
        {
            _indicator?.ShowProgress(recorder.Elapsed, _limit);
            return;
        }

        if (--_countdown > 0)
        {
            _indicator?.ShowCountdown(_countdown);
            return;
        }

        _tick.Interval = ProgressInterval;
        _ = RecordAsync();
    }

    private async Task RecordAsync()
    {
        var settings = _s.Config.Settings;
        string folder = VideoFolder;
        string path = CaptureMath.NextFreePath(folder, Loc.T("Capture_VideoPrefix"), ".mp4", DateTime.Now, settings.TimestampFileNames, File.Exists);
        var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(folder);
            _recorder = ScreenRecorder.ForMonitor(_recordMonitor!.Handle, _limit, _recordCursor,
                CaptureMath.NormalizeFrameRate(settings.RecordingFrameRate), settings.HardwareVideoEncoding);
            _indicator?.ShowProgress(TimeSpan.Zero, _limit);
            Log.Info($"Recording started: limit {_limit.TotalSeconds:0} s, {settings.RecordingFrameRate} fps, cursor {_recordCursor}, hardware encoder {settings.HardwareVideoEncoding}, no audio.");
            _recording = _recorder.RecordAsync(path);
            var result = await _recording;
            process.Refresh();
            long bytes = new FileInfo(path).Length;
            Log.Info($"Recording saved: {result.Frames} frames, {result.Duration.TotalSeconds:0.0} s, limit reached {result.ReachedLimit}, {bytes} bytes, " +
                $"app CPU {(process.TotalProcessorTime - cpuBefore).TotalMilliseconds:0} ms over {clock.Elapsed.TotalSeconds:0.0} s.");
            _s.Tray?.ShowNotification(Loc.T("Record_SavedTitle"),
                Loc.F(result.ReachedLimit ? "Record_SavedLimit" : "Record_Saved", CaptureMath.Format(result.Duration), Path.GetFileName(path)),
                onClick: () => ShowInExplorer(path));
        }
        catch (EncoderUnavailableException ex)
        {
            Log.Error("No usable video encoder.", ex);
            EndRecording();
            MessageDialog.Info(Loc.T("Record_Title"), Loc.T("Record_NoEncoder"));
        }
        catch (Exception ex) when (IsCaptureFailure(ex))
        {
            Log.Error("Recording failed.", ex);
            _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Record_Failed", ex.Message), warning: true);
        }
        finally
        {
            EndRecording();
        }
    }

    /// <summary>Releases the capture session, encoder and indicator (also after errors).</summary>
    private void EndRecording()
    {
        _tick.Stop();
        _recorder?.Dispose();
        _recorder = null;
        _recording = null;
        if (_indicator is { } indicator)
        {
            _indicator = null;
            indicator.Close();
            StateChanged?.Invoke();
        }
    }

    /// <summary>
    /// The encoding half on its own (Settings → Experimental): 2 seconds of generated frames go through the same
    /// H.264/MP4 encoder into a temporary file, which is deleted afterwards. Nothing of the screen is captured.
    /// </summary>
    public async Task<string> TestEncoderAsync()
    {
        string path = Path.Combine(Path.GetTempPath(), $"QesktopEasy-encoder-test-{Guid.NewGuid():N}.mp4");
        try
        {
            var clock = Stopwatch.StartNew();
            int frames = await Task.Run(() => ScreenRecorder.EncodeTestPatternAsync(path, 1280, 720, 30, 2));
            long bytes = new FileInfo(path).Length;
            Log.Info($"Encoder test: {frames} frames in {clock.ElapsedMilliseconds} ms, {bytes} bytes.");
            return Loc.F("Experimental_EncoderOk", frames, clock.Elapsed.TotalSeconds);
        }
        catch (Exception ex) when (IsCaptureFailure(ex))
        {
            Log.Error("Encoder test failed.", ex);
            return Loc.F("Experimental_EncoderFailed", ex.Message);
        }
        finally
        {
            try
            {
                File.Delete(path); // our own temporary file
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("The encoder test file could not be deleted.", ex);
            }
        }
    }

    public void Dispose()
    {
        _tick.Stop();
        if (_recorder is { } recorder && _recording is { } task)
        {
            // Closing during a recording: stop and let the encoder finish the file (its work does not need this thread).
            recorder.Stop();
            try
            {
                task.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException ex)
            {
                Log.Warn("The recording could not be finished while closing.", ex);
            }

            Log.Info("Recording stopped because Qesktop Easy is closing.");
        }

        _recorder?.Dispose();
        _recorder = null;
        _indicator?.Close();
        _indicator = null;
    }

    // ---- Helpers -------------------------------------------------------------------------

    private string ResolveFolder(string configured, Environment.SpecialFolder special)
    {
        if (!string.IsNullOrEmpty(configured))
        {
            return configured;
        }

        if (_s.Environment.IsSandbox)
        {
            return Path.Combine(_s.Environment.Paths.DataDirectory, "Captures"); // test runs never write into Pictures or Videos
        }

        return Path.Combine(Environment.GetFolderPath(special), "Qesktop Easy");
    }

    private static MonitorInfo MonitorUnderCursor(IReadOnlyList<MonitorInfo> monitors)
    {
        var c = DesktopLayer.GetCursorPosition();
        var point = new PixelPoint(c.X, c.Y);
        return monitors.FirstOrDefault(m => ScreenInfo.ToPixelRect(m.Bounds).Contains(point))
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors[0];
    }

    private static int IndexOf(IReadOnlyList<MonitorInfo> monitors, MonitorInfo monitor)
    {
        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].Handle == monitor.Handle)
            {
                return i;
            }
        }

        return 0;
    }

    private static bool IsCaptureFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or COMException or TimeoutException or InvalidOperationException
            or ArgumentException or NotSupportedException;

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Cannot open the capture folder.", ex);
        }
    }

    private static void ShowInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Warn("Cannot show the saved file.", ex);
        }
    }
}
