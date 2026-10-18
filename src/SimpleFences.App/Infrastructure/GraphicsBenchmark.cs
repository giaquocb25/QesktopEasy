using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using SimpleFences.App.ViewModels;
using SimpleFences.App.Views;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// <c>QesktopEasy.exe --bench-graphics &lt;file&gt;</c> (developer tool): real box windows on the desktop layer
/// (behind every application, never activated), each preset in turn; tiles are re-drawn a fixed number of
/// times and the process CPU time per redraw is written to the file. Touches no user data or settings.
/// </summary>
internal static class GraphicsBenchmark
{
    private const int Boxes = 4;
    private const int Redraws = 200;

    public static async Task RunAsync(string outputFile)
    {
        var report = new StringBuilder();
        report.AppendLine($"Graphics benchmark — {DateTime.Now:yyyy-MM-dd HH:mm}, {Environment.ProcessorCount} logical CPUs");
        report.AppendLine("Preset\tSurface\tApp CPU ms/redraw\tDWM CPU ms/redraw\tWall ms/redraw\tPrivate MB");

        using var icons = new IconCache();
        var frost = new FrostedBackdrop();
        frost.Rebuild(SystemVisuals.Wallpapers());
        var accent = ThemeInfo.AccentColor();
        var items = SampleItems();

        // Two rounds, and an unmeasured warm-up per preset: the first preset must not pay for JIT and caches.
        var order = new[] { GraphicsPreset.Low, GraphicsPreset.Medium, GraphicsPreset.High, GraphicsPreset.High, GraphicsPreset.Medium, GraphicsPreset.Low };
        foreach (var preset in order)
        {
            var graphics = GraphicsPolicy.Resolve(new GraphicsOptions { Preset = preset }, SystemVisualState.Default with { FrostAvailable = frost.IsAvailable });
            var windows = new List<BoxWindow>();
            var area = ScreenInfo.ToPixelRect(ScreenInfo.Primary().WorkArea);
            for (int b = 0; b < Boxes; b++)
            {
                var vm = new BoxViewModel(new BoxModel { Name = $"Bench {b + 1}" });
                vm.ApplyStyle(BoxStyle.CreateDefault(ThemeKind.Dark), accent, true, graphics, frost);
                vm.SyncItems(items);
                foreach (var item in vm.Items)
                {
                    (item.Icon, _) = await icons.GetAsync(item.FullPath, item.Item.LastWriteTimeUtc, 48, false);
                }

                var window = new BoxWindow(vm, new NoActions(), graphics);
                window.Initialize();
                window.ApplyBounds(new PixelRect(area.X + 40 + b * 400, area.Y + 60, 380, 280));
                window.Show();
                windows.Add(window);
            }

            await Task.Delay(1000); // first frames, icons
            await RedrawAsync(windows, Redraws / 2); // warm-up, not measured
            await Task.Delay(300);
            var process = Process.GetCurrentProcess();
            process.Refresh();
            var cpu0 = process.TotalProcessorTime;
            var dwm0 = DwmCpu();
            var clock = Stopwatch.StartNew();
            await RedrawAsync(windows, Redraws);
            process.Refresh();
            double cpu = (process.TotalProcessorTime - cpu0).TotalMilliseconds;
            var dwm1 = DwmCpu();
            string dwm = dwm0 is { } d0 && dwm1 is { } d1 ? ((d1 - d0).TotalMilliseconds / Redraws).ToString("0.00") : "n/a";
            double wall = clock.Elapsed.TotalMilliseconds;
            report.AppendLine($"{preset}\t{graphics.Surface}\t{cpu / Redraws:0.00}\t{dwm}\t{wall / Redraws:0.0}\t{process.PrivateMemorySize64 / 1048576.0:0.0}");
            foreach (var window in windows)
            {
                window.Close();
            }

            await Task.Delay(500);
        }

        File.WriteAllText(outputFile, report.ToString(), Encoding.UTF8);
    }

    /// <summary>Desktop Window Manager CPU time, when Windows lets this process read it (composition of plain windows happens there).</summary>
    private static TimeSpan? DwmCpu()
    {
        try
        {
            return Process.GetProcessesByName("dwm").Select(p => p.TotalProcessorTime).Aggregate(TimeSpan.Zero, (a, b) => a + b);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Toggles one tile per box per frame, so every box window is redrawn each time.</summary>
    private static async Task RedrawAsync(IReadOnlyList<BoxWindow> windows, int count)
    {
        for (int i = 0; i < count; i++)
        {
            foreach (var window in windows)
            {
                var tile = window.ViewModel.Items[i % window.ViewModel.Items.Count];
                tile.IsSelected = !tile.IsSelected;
            }

            await Task.Delay(16); // about one frame
        }
    }

    private static List<BoxItem> SampleItems()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system = Path.Combine(windows, "System32");
        var now = DateTime.UtcNow;
        var result = new List<BoxItem>();
        for (int i = 0; i < 10; i++)
        {
            result.Add(i % 2 == 0
                ? new BoxItem(Path.Combine(system, "notepad.exe"), $"App {i}.lnk", false, now, 0)
                : new BoxItem(Path.Combine(windows, "Web"), $"Folder {i}", true, now, 0));
        }

        return result;
    }

    /// <summary>A box that only draws: every interaction is ignored.</summary>
    private sealed class NoActions : IBoxActions
    {
        public GlobalSettings Settings { get; } = new();

        public SnapContext GetSnapContext(BoxViewModel box, double scale, bool snapping) => new(SnapOptions.None, [], [], 100, 40);

        public void BoxMoved(BoxViewModel box, PixelRect windowRect) { }

        public void BoxResized(BoxViewModel box, PixelRect windowRect) { }

        public void ToggleCollapse(BoxViewModel box) { }

        public void TitleDoubleClicked(BoxViewModel box) { }

        public void ShowBoxMenu(BoxViewModel box, POINT screenPoint) { }

        public void ShowItemMenu(BoxViewModel box, IReadOnlyList<BoxItemViewModel> items, POINT screenPoint, bool extendedVerbs) { }

        public void OpenItem(BoxViewModel box, BoxItemViewModel item) { }

        public void RenameBox(BoxViewModel box, string newName) { }

        public void RenameItem(BoxViewModel box, BoxItemViewModel item, string newName) { }

        public DropEffects QueryDrop(BoxViewModel box, IReadOnlyList<string> paths, DropEffects allowed) => DropEffects.None;

        public void DropItems(BoxViewModel box, IReadOnlyList<string> paths, bool moveAllowed, int? insertIndex) { }

        public bool IsOwnItems(BoxViewModel box, IReadOnlyList<string> paths) => false;

        public void ReorderItems(BoxViewModel box, IReadOnlyList<string> paths, int insertIndex) { }

        public void DpiChanged(BoxViewModel box) { }
    }
}
