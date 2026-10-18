using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SimpleFences.App.Views;
using SimpleFences.Capture;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// <c>QesktopEasy.exe --test-capture &lt;folder&gt;</c>: proof that screenshots and recording work on this PC, without
/// capturing anything of the user's screen. A test window with moving content is created off-screen (never
/// activated), photographed and recorded for 3 seconds; the MP4 is then read back. Results go to capture-test.txt.
/// </summary>
internal static class CaptureSelfTest
{
    public static async Task RunAsync(string directory)
    {
        directory = System.IO.Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var report = new StringBuilder();
        report.AppendLine($"Windows build {Environment.OSVersion.Version.Build}; Windows.Graphics.Capture supported: {ScreenCapture.IsSupported()}");

        var (window, timer) = CreateTestWindow();
        var hwnd = new WindowInteropHelper(window).Handle;
        await Task.Delay(600); // let WPF draw the window before the first capture
        try
        {
            string png = System.IO.Path.Combine(directory, $"capture-window-{DateTime.Now:HHmmss}.png");
            var clock = Stopwatch.StartNew();
            await ScreenCapture.SaveWindowAsync(hwnd, png);
            report.AppendLine($"Screenshot: {new FileInfo(png).Length} bytes in {clock.ElapsedMilliseconds} ms → {System.IO.Path.GetFileName(png)}");

            string mp4 = System.IO.Path.Combine(directory, $"capture-window-{DateTime.Now:HHmmss}.mp4");
            var process = Process.GetCurrentProcess();
            var cpuBefore = process.TotalProcessorTime;
            clock.Restart();
            using var recorder = ScreenRecorder.ForWindow(hwnd, TimeSpan.FromSeconds(3), includeCursor: false);
            var result = await recorder.RecordAsync(mp4);
            process.Refresh();
            report.AppendLine($"Recording: {result.Frames} frames, {result.Duration.TotalSeconds:0.00} s recorded, limit reached: {result.ReachedLimit}, " +
                $"wall {clock.Elapsed.TotalSeconds:0.00} s, app CPU {(process.TotalProcessorTime - cpuBefore).TotalMilliseconds:0} ms, {new FileInfo(mp4).Length} bytes");

            report.AppendLine(await DescribeVideoAsync(mp4));
        }
        catch (Exception ex)
        {
            report.AppendLine($"FAILED: {ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}");
            report.AppendLine(ex.StackTrace);
        }

        // The encoding half on its own: 3 s of generated moving frames (an off-screen window is not redrawn by Windows).
        try
        {
            string mp4 = System.IO.Path.Combine(directory, $"encoder-test-{DateTime.Now:HHmmss}.mp4");
            var process = Process.GetCurrentProcess();
            var cpuBefore = process.TotalProcessorTime;
            var clock = Stopwatch.StartNew();
            int frames = await ScreenRecorder.EncodeTestPatternAsync(mp4, 1280, 720, 30, 3);
            process.Refresh();
            report.AppendLine($"Encoder test: {frames} frames 1280×720 @30 fps encoded in {clock.Elapsed.TotalSeconds:0.00} s, " +
                $"app CPU {(process.TotalProcessorTime - cpuBefore).TotalMilliseconds:0} ms (including generating the frames), {new FileInfo(mp4).Length} bytes");
            report.AppendLine(await DescribeVideoAsync(mp4));
        }
        catch (Exception ex)
        {
            report.AppendLine($"Encoder test FAILED: {ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}");
        }
        finally
        {
            timer.Stop();
            window.Close();
        }

        File.WriteAllText(System.IO.Path.Combine(directory, "capture-test.txt"), report.ToString());
        Console.WriteLine(report.ToString());
    }

    private static async Task<string> DescribeVideoAsync(string path)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var video = await file.Properties.GetVideoPropertiesAsync();
        return $"  MP4 read back by Windows: {video.Width}×{video.Height}, duration {video.Duration.TotalSeconds:0.00} s, bitrate {video.Bitrate / 1000} kbit/s";
    }

    /// <summary>A 640×360 window far outside every screen, animated so consecutive frames differ.</summary>
    private static (Window Window, DispatcherTimer Timer) CreateTestWindow()
    {
        var box = new Rectangle { Width = 80, Height = 80, Fill = Brushes.OrangeRed };
        var label = new TextBlock { Foreground = Brushes.White, FontSize = 28, Margin = new Thickness(20) };
        var canvas = new Canvas { Background = new LinearGradientBrush(Color.FromRgb(0x1D, 0x35, 0x57), Color.FromRgb(0x2A, 0x9D, 0x8F), 30) };
        canvas.Children.Add(box);
        canvas.Children.Add(label);
        var window = new Window
        {
            Title = "Qesktop Easy capture test",
            Width = 640,
            Height = 360,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
            Content = canvas,
        };
        WindowTheming.MakeNonActivating(window);
        window.Show();
        var started = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            double t = started.Elapsed.TotalSeconds;
            Canvas.SetLeft(box, 280 + Math.Cos(t * 3) * 220);
            Canvas.SetTop(box, 140 + Math.Sin(t * 3) * 100);
            label.Text = $"{t:0.00} s";
        };
        timer.Start();
        return (window, timer);
    }
}
