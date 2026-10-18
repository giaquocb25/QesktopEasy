using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using SimpleFences.App.Infrastructure;
using SimpleFences.Shell;

namespace SimpleFences.App.Views;

/// <summary>
/// A small, quiet offer near the notification area. It never takes the keyboard focus (clicks work without
/// activating it) and closes by itself after a while; ignoring it counts as "no".
/// </summary>
public partial class SuggestionWindow : Window
{
    private readonly DispatcherTimer _timeout = new() { Interval = TimeSpan.FromSeconds(20) };

    public SuggestionWindow(string message)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        Message.Text = message;
        _timeout.Tick += (_, _) => Close();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            DesktopLayer.SetNoActivate(hwnd, true);
            SystemVisuals.RoundCorners(hwnd);
            HwndSource.FromHwnd(hwnd)!.AddHook(WndProc);
        };
        Loaded += (_, _) =>
        {
            if (!PlaceOnScreen)
            {
                return; // off-screen rendering
            }

            var area = ScreenInfo.ToPixelRect(ScreenInfo.Primary().WorkArea);
            double scale = ScreenInfo.Scale(ScreenInfo.Primary().Dpi);
            Left = (area.X + area.Width) / scale - ActualWidth - 16;
            Top = (area.Y + area.Height) / scale - ActualHeight - 16;
            _timeout.Start();
        };
        Closed += (_, _) => _timeout.Stop();
    }

    public event Action? Accepted;

    /// <summary>False only for off-screen rendering (documentation).</summary>
    public bool PlaceOnScreen { get; init; } = true;

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        Close();
        Accepted?.Invoke();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmMouseActivate = 0x0021, MaNoActivate = 3;
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate); // clicks reach the buttons, the game or app in front keeps the focus
        }

        return IntPtr.Zero;
    }
}
