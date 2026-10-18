using System.Windows;
using System.Windows.Interop;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.Core.Capture;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Shell;

namespace SimpleFences.App.Views;

/// <summary>
/// The red "recording" bar at the top of the recorded monitor: elapsed time, limit and a Stop button. It is always
/// visible while recording (no hidden recording), never takes the focus, and is left out of the video itself.
/// </summary>
public partial class RecordingIndicatorWindow : Window
{
    private readonly MonitorInfo _monitor;
    private bool _dotOn; // the first progress update shows the dot fully lit

    public RecordingIndicatorWindow(MonitorInfo monitor)
    {
        InitializeComponent();
        _monitor = monitor;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            DesktopLayer.SetNoActivate(hwnd, true);
            HwndSource.FromHwnd(hwnd)!.AddHook(WndProc);
            if (!CaptureWindows.ExcludeFromCapture(hwnd))
            {
                Log.Info("The recording indicator cannot be excluded from capture on this Windows version; it may appear in the video.");
            }

            if (PlaceOnScreen)
            {
                Place(hwnd);
            }
        };
    }

    public event Action? StopRequested;

    /// <summary>False only for off-screen rendering (documentation).</summary>
    public bool PlaceOnScreen { get; init; } = true;

    public void ShowCountdown(int seconds)
    {
        StatusText.Text = Loc.F("Record_Countdown", seconds);
        Dot.Opacity = 0.45;
    }

    public void ShowProgress(TimeSpan elapsed, TimeSpan limit)
    {
        StatusText.Text = Loc.F("Record_Progress", CaptureMath.FormatProgress(elapsed, limit));
        _dotOn = !_dotOn; // blinks every update: clearly "live"
        Dot.Opacity = _dotOn ? 1 : 0.35;
    }

    public void ShowFinishing()
    {
        StatusText.Text = Loc.T("Record_Finishing");
        Dot.Opacity = 1;
        StopButton.IsEnabled = false;
    }

    private void Place(IntPtr hwnd)
    {
        var area = ScreenInfo.ToPixelRect(_monitor.WorkArea);
        double scale = ScreenInfo.Scale(_monitor.Dpi);
        int width = ScreenInfo.ToPx(Width, scale), height = ScreenInfo.ToPx(Height, scale);
        DesktopLayer.SetBounds(hwnd, area.X + (area.Width - width) / 2, area.Y + ScreenInfo.ToPx(10, scale), width, height);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => StopRequested?.Invoke();

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmMouseActivate = 0x0021, MaNoActivate = 3;
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate); // the recorded app keeps the keyboard focus
        }

        return IntPtr.Zero;
    }
}
