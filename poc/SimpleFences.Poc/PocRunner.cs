using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleFences.Shell;

namespace SimpleFences.Poc;

/// <summary>
/// Automated proof of concept for docs/adr/0001: desktop layer, focus, z-order guard, Win+D,
/// shell icons, shortcuts, ShellExecute, shell context menu, desktop icon positions and OLE drag-drop.
/// Only files created by the PoC itself (in %TEMP%) are touched.
/// </summary>
internal sealed class PocRunner
{
    private readonly string _outDir;
    private readonly bool _interactive;
    private readonly List<(string Name, bool Pass, string Detail)> _results = [];
    private readonly StringBuilder _log = new();

    public PocRunner(string outDir, bool interactive)
    {
        _outDir = outDir;
        _interactive = interactive;
    }

    public async Task<int> RunAsync()
    {
        Directory.CreateDirectory(_outDir);
        string temp = Path.Combine(Path.GetTempPath(), "SimpleFences.Poc." + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        ShellLog.Sink = (message, ex) => Log($"[shell] {message} {ex?.GetType().Name}: {ex?.Message}");

        Log($"SimpleFences PoC — {DateTime.Now:s} — Windows build {Environment.OSVersion.Version.Build}, interactive={_interactive}");
        PocBoxWindow? box = null;
        try
        {
            IntPtr host = DesktopLayer.FindDesktopHost();
            Check("Tìm thấy cửa sổ Desktop chứa SHELLDLL_DefView", host != IntPtr.Zero && DesktopLayer.FindDefView(host) != IntPtr.Zero,
                $"host=0x{host:X} class={DesktopLayer.GetClassName(host)}");

            IntPtr foregroundBefore = DesktopLayer.GetForegroundWindow();
            Log($"Foreground trước khi hiện box: 0x{foregroundBefore:X} {DesktopLayer.GetClassName(foregroundBefore)} \"{PocNative.Title(foregroundBefore)}\"");

            box = new PocBoxWindow();
            IntPtr hwnd = new WindowInteropHelper(box).EnsureHandle();
            HwndSource.FromHwnd(hwnd)!.AddHook(BoxHook);
            DesktopLayer.ApplyDesktopWindowStyle(hwnd);

            var primary = DisplayMonitors.GetAll().First(m => m.IsPrimary);
            int w = (int)(360 * primary.Dpi / 96.0), h = (int)(260 * primary.Dpi / 96.0);
            int x = primary.WorkArea.Right - w - (int)(40 * primary.Dpi / 96.0);
            int y = primary.WorkArea.Top + (int)(80 * primary.Dpi / 96.0);
            DesktopLayer.SetBounds(hwnd, x, y, w, h);
            DesktopLayer.PlaceAboveDesktop([hwnd], host);
            box.Show();
            await Task.Delay(600);

            IntPtr foregroundAfter = DesktopLayer.GetForegroundWindow();
            Check("Hiện box không lấy focus", foregroundAfter != hwnd && foregroundAfter == foregroundBefore,
                $"foreground sau = 0x{foregroundAfter:X} {DesktopLayer.GetClassName(foregroundAfter)}");

            long ex = PocNative.GetWindowLongPtrW(hwnd, -20);
            Check("Box có WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE (không có trên taskbar/Alt+Tab)",
                (ex & 0x80) != 0 && (ex & 0x08000000) != 0, $"exstyle=0x{ex:X}");

            Check("Box nằm ngay trên cửa sổ Desktop", DesktopLayer.IsDirectlyAboveDesktop(hwnd, [hwnd], host), DescribeZOrder(hwnd, host));
            if (foregroundBefore != IntPtr.Zero && !DesktopLayer.IsDesktopWindow(foregroundBefore))
            {
                Check("Cửa sổ ứng dụng đang mở nằm trên box (box không che ứng dụng)", DesktopLayer.IsAbove(foregroundBefore, hwnd),
                    $"\"{PocNative.Title(foregroundBefore)}\"");
            }

            // Another program (or activation) asking to bring the box to the top must be ignored.
            PocNative.SetWindowPos(hwnd, PocNative.HWND_TOP, 0, 0, 0, 0, PocNative.SWP_NOMOVE | PocNative.SWP_NOSIZE | PocNative.SWP_NOACTIVATE);
            await Task.Delay(150);
            Check("Yêu cầu đưa box lên trên (HWND_TOP) bị chặn bởi WM_WINDOWPOSCHANGING", DesktopLayer.IsDirectlyAboveDesktop(hwnd, [hwnd], host),
                DescribeZOrder(hwnd, host));

            // Diagnostic: is HWND_BOTTOM enough on this build?
            PocNative.SetWindowPos(hwnd, PocNative.HWND_BOTTOM, 0, 0, 0, 0,
                PocNative.SWP_NOMOVE | PocNative.SWP_NOSIZE | PocNative.SWP_NOACTIVATE | PocNative.SWP_NOSENDCHANGING);
            bool hiddenBehindDesktop = DesktopLayer.IsAbove(host, hwnd);
            Record("Chẩn đoán: HWND_BOTTOM", true,
                hiddenBehindDesktop ? "HWND_BOTTOM đặt box DƯỚI Progman (bị che) → cần neo trên cửa sổ Desktop" : "HWND_BOTTOM giữ box trên Progman");
            DesktopLayer.PlaceAboveDesktop([hwnd], host);
            Check("Neo lại trên Desktop sau HWND_BOTTOM", DesktopLayer.IsDirectlyAboveDesktop(hwnd, [hwnd], host), string.Empty);

            IntPtr activate = PocNative.SendMessage(hwnd, PocNative.WM_MOUSEACTIVATE, host, new IntPtr((0x201 << 16) | 1));
            Check("WM_MOUSEACTIVATE trả về MA_NOACTIVATE (nhấp không kích hoạt)", activate.ToInt32() == 3, $"result={activate}");

            var before = DesktopLayer.GetWindowRect(hwnd);
            DesktopLayer.SetBounds(hwnd, before.Left - 40, before.Top + 30, before.Width + 60, before.Height + 40);
            await Task.Delay(150);
            var after = DesktopLayer.GetWindowRect(hwnd);
            double scale = DesktopLayer.GetDpi(hwnd) / 96.0;
            bool layoutFollows = Math.Abs(box.ActualWidth * scale - after.Width) <= 2;
            Check("Di chuyển & đổi kích thước (pixel vật lý), WPF layout theo kịp",
                after.Left == before.Left - 40 && after.Width == before.Width + 60 && layoutFollows,
                $"{before.Left},{before.Top} {before.Width}x{before.Height} → {after.Left},{after.Top} {after.Width}x{after.Height}; ActualWidth={box.ActualWidth:F0} DIP @ {scale:P0}");
            Check("Z-order giữ nguyên sau khi di chuyển", DesktopLayer.IsDirectlyAboveDesktop(hwnd, [hwnd], host), string.Empty);

            await ShellChecksAsync(box, temp);

            SaveVisual(box, Path.Combine(_outDir, "box-render.png"));

            if (_interactive)
            {
                await InteractiveChecksAsync(box, hwnd, temp);
            }
        }
        catch (Exception ex)
        {
            Check("Không có ngoại lệ", false, ex.ToString());
        }
        finally
        {
            box?.Close();
            ShellLog.Sink = null;
            TryDelete(temp);
        }

        return WriteReport();
    }

    private async Task ShellChecksAsync(PocBoxWindow box, string temp)
    {
        string txt = Path.Combine(temp, "Ghi chú.txt");
        File.WriteAllText(txt, "SimpleFences PoC");
        string folder = Directory.CreateDirectory(Path.Combine(temp, "Thư mục con")).FullName;
        string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "notepad.exe");
        string notepadLink = Path.Combine(temp, "Notepad.lnk");
        ShortcutFactory.Create(notepadLink, notepad);

        using var icons = new ShellIconProvider();
        var shown = new List<PocItem>();
        foreach (var (label, path) in new[] { ("notepad.exe", notepad), ("thư mục", folder), ("shortcut", notepadLink), ("file .txt", txt) })
        {
            var visual = await icons.GetAsync(path, 48, allowThumbnail: true);
            bool ok = visual?.Icon is { } px && px.HasVisiblePixels();
            if (ok)
            {
                var image = ToBitmap(visual!.Icon!);
                shown.Add(new PocItem(visual.DisplayName ?? label, image));
                PocNative.SavePng(image, Path.Combine(_outDir, $"icon-{shown.Count}.png"));
            }

            Check($"Icon thật từ Shell: {label}", ok, $"{visual?.Icon?.Width}x{visual?.Icon?.Height}, tên hiển thị=\"{visual?.DisplayName}\"");
        }

        var overlay = await icons.GetLinkOverlayAsync();
        Check("Mũi tên shortcut chuẩn (SIID_LINK)", overlay?.Icon?.HasVisiblePixels() == true, $"{overlay?.Icon?.Width}x{overlay?.Icon?.Height}");
        box.SetItems(shown);

        string target = ShortcutFactory.ReadTarget(notepadLink) ?? string.Empty;
        Check("Tạo & đọc shortcut .lnk (IShellLink)", string.Equals(target, notepad, StringComparison.OrdinalIgnoreCase), target);

        // Open a shortcut the same way a double-click does. The target writes a marker file and exits.
        string marker = Path.Combine(temp, "opened.txt");
        string cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        string runLink = Path.Combine(temp, "Chạy thử.lnk");
        ShortcutFactory.Create(runLink, cmd, $"/c echo ok> \"{marker}\"", showCommand: 7 /* SW_SHOWMINNOACTIVE */);
        var open = ShellLauncher.Open(runLink);
        bool opened = false;
        for (int i = 0; i < 40 && !opened; i++)
        {
            await Task.Delay(200);
            opened = File.Exists(marker);
        }

        Check("Mở shortcut/chương trình bằng ShellExecuteEx (như nhấp đúp)", open.Success && opened, open.Message ?? "marker created");

        var menu = ShellContextMenu.Describe([txt]);
        var verbs = menu.Where(m => m.Verb is not null).Select(m => m.Verb!).ToList();
        Check("Menu chuột phải thật của Windows (IContextMenu) cho 1 file",
            menu.Count >= 4 && verbs.Contains("properties", StringComparer.OrdinalIgnoreCase),
            $"{menu.Count} mục: " + string.Join(" | ", menu.Select(m => m.Verb is null ? m.Text : $"{m.Text} [{m.Verb}]")));

        var multi = ShellContextMenu.Describe([txt, notepadLink, folder]);
        Check("Menu chuột phải cho nhiều mục cùng lúc", multi.Count >= 3, $"{multi.Count} mục");

        var desktopIcons = DesktopIconReader.Read();
        int withPath = desktopIcons.Count(i => i.FileSystemPath is not null);
        var sample = desktopIcons.FirstOrDefault();
        Check("Đọc icon Desktop và vị trí (IFolderView, chỉ đọc)", desktopIcons.Count > 0,
            $"{desktopIcons.Count} icon, {withPath} có đường dẫn file; ví dụ ô: {sample?.ScreenBounds.Left},{sample?.ScreenBounds.Top} {sample?.ScreenBounds.Width}x{sample?.ScreenBounds.Height}");
        await Task.Delay(200);
    }

    private async Task InteractiveChecksAsync(PocBoxWindow box, IntPtr hwnd, string temp)
    {
        using var messageWindow = new MessageWindow("PocMessages");
        using var keeper = new DesktopLayerKeeper(messageWindow, () => [hwnd]);
        Check("WinEvent hook (out-of-context) hoạt động", keeper.IsHookActive, string.Empty);

        IntPtr appWindow = DesktopLayer.GetForegroundWindow();
        bool appIsReal = appWindow != IntPtr.Zero && !DesktopLayer.IsDesktopWindow(appWindow);
        ToggleDesktop();
        await Task.Delay(1800);
        IntPtr host = DesktopLayer.FindDesktopHost();
        IntPtr fg = DesktopLayer.GetForegroundWindow();
        bool desktopRaised = appIsReal && DesktopLayer.IsAbove(host, appWindow);
        Log($"Sau Win+D: foreground=0x{fg:X} {DesktopLayer.GetClassName(fg)}; Desktop được nâng lên trên ứng dụng={desktopRaised}; số lần neo lại={keeper.CorrectionCount}");
        Check("Sau Win+D (Show desktop): box vẫn hiển thị trên Desktop",
            DesktopLayer.IsDirectlyAboveDesktop(hwnd, [hwnd], host) && (!desktopRaised || DesktopLayer.IsAbove(hwnd, appWindow)),
            DescribeZOrder(hwnd, host));

        var rect = DesktopLayer.GetWindowRect(hwnd);
        var capture = PocNative.CaptureScreen(rect.Left, rect.Top, rect.Width, rect.Height);
        PocNative.SavePng(capture, Path.Combine(_outDir, "screen-after-show-desktop.png"));

        // Real OLE drag & drop: a topmost helper window starts SHDoDragDrop, simulated mouse input drops it on the box.
        string dragFile = Path.Combine(temp, "Kéo thả thử.txt");
        File.WriteAllText(dragFile, "drag");
        var source = new PocDragSource(dragFile);
        var sourceHelper = new WindowInteropHelper(source);
        sourceHelper.EnsureHandle();

        // Clicking must not activate anything, otherwise Windows leaves "Show desktop" mode and the
        // second ToggleDesktop would hide the user's windows again instead of restoring them.
        DesktopLayer.SetNoActivate(sourceHelper.Handle, true);
        double scale = DesktopLayer.GetDpi(hwnd) / 96.0;
        int sx = rect.Left - (int)(150 * scale), sy = rect.Top + (int)(40 * scale);
        DesktopLayer.SetBounds(sourceHelper.Handle, sx, sy, (int)(120 * scale), (int)(90 * scale));
        source.Show();
        await Task.Delay(400);

        var srcRect = DesktopLayer.GetWindowRect(sourceHelper.Handle);
        var cursor = DesktopLayer.GetCursorPosition();
        int fromX = srcRect.Left + srcRect.Width / 2, fromY = srcRect.Top + srcRect.Height / 2;
        int toX = rect.Left + rect.Width / 2, toY = rect.Top + rect.Height / 2;
        var target = new SimpleFences.Shell.Interop.POINT(toX, toY);

        // Safety: never release the mouse unless the box itself is under the drop point, otherwise the
        // test file could land on the real desktop. If the box is not there, cancel the drag with Escape.
        if (DesktopLayer.TopLevelWindowFromPoint(target) != hwnd || DesktopLayer.TopLevelWindowFromPoint(new SimpleFences.Shell.Interop.POINT(fromX, fromY)) != sourceHelper.Handle)
        {
            Check("Kéo thả OLE thật vào box (cửa sổ layered + NOACTIVATE)", false, "bỏ qua: box hoặc nguồn kéo không nằm dưới con trỏ");
        }
        else
        {
            var dropTask = box.WaitForDropAsync(TimeSpan.FromSeconds(10));
            bool cancelled = false;
            _ = Task.Run(async () =>
            {
                PocNative.MouseMoveAbsolute(fromX, fromY);
                await Task.Delay(150);
                PocNative.MouseButton(down: true);
                await Task.Delay(250);
                for (int i = 1; i <= 25; i++)
                {
                    PocNative.MouseMoveAbsolute(fromX + (toX - fromX) * i / 25, fromY + (toY - fromY) * i / 25);
                    await Task.Delay(30);
                }

                await Task.Delay(300);
                if (DesktopLayer.TopLevelWindowFromPoint(target) != hwnd)
                {
                    cancelled = true;
                    PocNative.KeyPress(0x1B); // VK_ESCAPE cancels the OLE drag
                }

                PocNative.MouseButton(down: false);
            });

            var drop = await dropTask;
            await Task.Delay(300);
            Check("Kéo thả OLE thật vào box (cửa sổ layered + NOACTIVATE)",
                drop is not null && drop.Paths.Length == 1 && string.Equals(drop.Paths[0], dragFile, StringComparison.OrdinalIgnoreCase),
                drop is null ? $"không nhận được drop (drag bắt đầu={source.DragStarted}, đã hủy an toàn={cancelled})" : $"nhận {string.Join(", ", drop.Paths)}; nguồn cho phép={drop.OfferedEffects}; kết quả nguồn={source.Result}");
        }

        Check("File nguồn còn nguyên sau drop (box trả DROPEFFECT_NONE)", File.Exists(dragFile), string.Empty);
        source.Close();
        PocNative.SetCursorPos(cursor.X, cursor.Y);

        ToggleDesktop();
        await Task.Delay(1800);
        host = DesktopLayer.FindDesktopHost();
        Log($"Số lần neo lại tổng cộng: {keeper.CorrectionCount}");
        Check("Sau khi tắt Show desktop: box về lại lớp Desktop", DesktopLayer.IsDirectlyAboveDesktop(hwnd, [hwnd], host), DescribeZOrder(hwnd, host));
        if (appIsReal)
        {
            Check("…và cửa sổ ứng dụng lại nằm trên box", DesktopLayer.IsAbove(appWindow, hwnd), $"\"{PocNative.Title(appWindow)}\"");
        }
    }

    private static IntPtr BoxHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        var result = DesktopLayer.ProcessWindowMessage(msg, wParam, lParam);
        if (result is IntPtr value)
        {
            handled = true;
            return value;
        }

        return IntPtr.Zero;
    }

    private static void ToggleDesktop()
    {
        var type = Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!;
        object shell = Activator.CreateInstance(type)!;
        try
        {
            ((dynamic)shell).ToggleDesktop();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static string DescribeZOrder(IntPtr box, IntPtr host)
    {
        var windows = PocNative.VisibleWindowsTopToBottom();
        int boxIndex = windows.IndexOf(box), hostIndex = windows.IndexOf(host);
        int from = Math.Max(0, Math.Min(boxIndex, hostIndex) - 2);
        int to = Math.Min(windows.Count - 1, Math.Max(boxIndex, hostIndex) + 1);
        var parts = new List<string>();
        for (int i = from; i <= to; i++)
        {
            string tag = windows[i] == box ? "BOX" : windows[i] == host ? "DESKTOP" : DesktopLayer.GetClassName(windows[i]);
            parts.Add($"#{i}:{tag}");
        }

        return $"z-order hiển thị (trên→dưới): {string.Join(" > ", parts)}";
    }

    private static BitmapSource ToBitmap(IconPixels px)
    {
        var bmp = BitmapSource.Create(px.Width, px.Height, 96, 96, PixelFormats.Pbgra32, null, px.Bgra, px.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    private static void SaveVisual(Window window, string path)
    {
        if (window.Content is not FrameworkElement root || root.ActualWidth <= 0)
        {
            return;
        }

        double scale = DesktopLayer.GetDpi(new WindowInteropHelper(window).Handle) / 96.0;
        var rtb = new RenderTargetBitmap((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(root);
        PocNative.SavePng(rtb, path);
    }

    private void Check(string name, bool pass, string detail) => Record(name, pass, detail);

    private void Record(string name, bool pass, string detail)
    {
        _results.Add((name, pass, detail));
        Log($"[{(pass ? "PASS" : "FAIL")}] {name}{(string.IsNullOrEmpty(detail) ? string.Empty : " — " + detail)}");
    }

    private void Log(string line)
    {
        _log.AppendLine(line);
        Console.WriteLine(line);
    }

    private int WriteReport()
    {
        int failures = _results.Count(r => !r.Pass);
        Log($"Tổng: {_results.Count - failures}/{_results.Count} PASS, {failures} FAIL");
        File.WriteAllText(Path.Combine(_outDir, "results.txt"), _log.ToString(), Encoding.UTF8);
        return failures;
    }

    private static void TryDelete(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // A just-launched process may still hold the folder; it's in %TEMP%.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
