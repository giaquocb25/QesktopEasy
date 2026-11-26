using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.App.Views;
using SimpleFences.App.Views.Settings;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// <c>QesktopEasy.exe --render-ui &lt;folder&gt;</c>: renders boxes, every Settings page and the dialogs
/// to PNG files for visual review and documentation. Windows are created off-screen and never
/// activated; no configuration, Desktop file or registry value is read or written.
/// </summary>
internal static class UiRenderer
{
    private const double Scale = 1.25;

    public static async Task RunAsync(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        using var icons = new IconCache();
        icons.EnsureLinkOverlay();
        var accent = ThemeInfo.AccentColor();
        var samples = SampleItems();

        var dark = BoxStyle.CreateDefault(ThemeKind.Dark);
        var light = BoxStyle.CreateDefault(ThemeKind.Light);
        var custom = BoxStyle.CreateDefault(ThemeKind.Dark);
        custom.BackgroundColor = "#1F3A5F";
        custom.BackgroundOpacity = 0.45;
        custom.CornerRadius = 16;
        custom.BorderColor = "#3FA9F5";
        custom.BorderOpacity = 0.7;
        custom.TitleAlignment = TitleAlignment.Center;
        custom.IconSize = 64;

        await Task.Delay(300); // let the shortcut overlay arrive
        await RenderBoxAsync(directory, "box-dark.png", dark, samples, icons, accent, model => model.Name = Loc.T("Box_FirstName"));
        await RenderBoxAsync(directory, "box-light.png", light, samples, icons, accent, model => model.Name = Loc.T("Preview_Folder"));
        await RenderBoxAsync(directory, "box-custom.png", custom, samples.Take(4).ToList(), icons, accent, model => model.Name = "Dự án");
        await RenderBoxAsync(directory, "box-empty.png", dark, [], icons, accent, model => model.Name = Loc.F("Box_DefaultName", 2));
        await RenderBoxAsync(directory, "box-collapsed.png", dark, samples, icons, accent, model =>
        {
            model.Name = Loc.T("Box_FirstName");
            model.IsCollapsed = true;
        }, height: 40);
        await RenderBoxAsync(directory, "box-arrange.png", dark, samples, icons, accent, model => model.Name = Loc.T("Box_FirstName"), afterLayout: (vm, view) =>
        {
            // Dragging the selected icon between the second and third tile.
            var tiles = view.GetTileBounds();
            var insertion = ManualOrder.FindInsertion(tiles, tiles[2].X + 4, tiles[2].Y + 10);
            vm.Items[^1].IsSelected = true;
            vm.ShowInsertionAt(insertion.MarkerX, insertion.MarkerY, insertion.MarkerHeight);
        });
        await RenderPresetsAsync(directory, icons, accent, samples);

        var host = new PreviewSettingsHost();
        var preview = new BoxViewModel(new BoxModel { Name = Loc.T("Preview_BoxName") });
        preview.ApplyStyle(host.Config.DefaultStyle, accent, true);
        preview.LinkOverlay = icons.LinkOverlay;
        preview.SyncItems(samples.Take(4).ToList());
        await LoadIconsAsync(preview, icons);

        var vm = new SettingsViewModel(host, preview);
        var settings = new SettingsWindow(vm);
        await ShowOffscreenAsync(settings, 980, 720);
        Save(RenderWindow(settings), Path.Combine(directory, "settings-basic-nav.png"));
        vm.ShowAdvanced = true;
        var pages = SettingsNavigation.Basic.Concat(SettingsNavigation.Advanced).ToList();
        foreach (var page in pages)
        {
            vm.SelectedPage = page;
            await IdleAsync();
            string name = page.ToString().ToLowerInvariant();
            Save(RenderWindow(settings), Path.Combine(directory, $"settings-{name}.png"));
            if (page == SettingsPage.Appearance)
            {
                CaptureNative(settings, Path.Combine(directory, "settings-window.png"));
            }

            Save(RenderElement(settings.PageHost, settings.Background), Path.Combine(directory, $"settings-{name}-full.png"));
        }

        foreach (var expander in FindAll<Expander>(settings))
        {
            expander.IsExpanded = true;
        }

        foreach (var page in pages.Where(p => p is SettingsPage.Appearance or SettingsPage.Boxes or SettingsPage.Backup))
        {
            vm.SelectedPage = page;
            await IdleAsync();
            Save(RenderElement(settings.PageHost, settings.Background), Path.Combine(directory, $"settings-{page.ToString().ToLowerInvariant()}-advanced.png"));
        }

        vm.ShowInfo(Loc.T("Settings_ResetDone"));
        vm.SelectedPage = SettingsPage.Appearance;
        await IdleAsync();
        Save(RenderWindow(settings), Path.Combine(directory, "settings-infobar.png"));
        settings.Close();

        var quick = new QuickActionsWindow(
        [
            new("new-box", G(0xE710), Loc.T("QA_NewBox"), null, () => { }),
            new("draw-box", G(0xE70F), Loc.T("QA_DrawBox"), null, () => { }),
            new("toggle-boxes", G(0xED1A), Loc.T("QA_HideBoxes"), "Ctrl+Alt+D", () => { }),
            new("launcher", G(0xE721), Loc.T("QA_Launcher"), "Ctrl+Alt+Space", () => { }),
            new("new-note", G(0xE70B), Loc.T("QA_NewNote"), null, () => { }),
            new("new-reminder", G(0xE823), Loc.T("QA_NewReminder"), null, () => { }),
            new("focus", G(0xE708), Loc.T("QA_Focus"), null, () => { }),
            new("cleanup", G(0xEA99), Loc.T("QA_Cleanup"), null, () => { }),
            new("profiles", G(0xE716), Loc.T("QA_Profiles"), null, () => { }),
            new("screenshot", G(0xE722), Loc.T("QA_Screenshot"), Loc.T("QA_ScreenshotTip"), () => { }),
            new("record", G(0xE714), Loc.T("QA_Record"), Loc.T("QA_RecordTip"), () => { }),
            new("save-layout", G(0xE74E), Loc.T("QA_SaveLayout"), null, () => { }),
            new("open-folder", G(0xE838), Loc.T("QA_OpenFolder"), null, () => { }),
            new("settings", G(0xE713), Loc.T("QA_Settings"), null, () => { }),
        ]) { PlaceNearTray = false };
        static string G(int code) => char.ConvertFromUtf32(code);
        await RenderDialogAsync(quick, directory, "quick-actions.png", 0, 0);
        await RenderWidgetsAsync(directory, accent);
        await RenderAutomationAsync(directory, icons);
        await RenderDialogAsync(new PlacePickerWindow(new Core.Widgets.WeatherPlace("Đà Nẵng", 16.05, 108.21)), directory, "dialog-place.png", 0, 0);
        await RenderDialogAsync(new ReminderEditorWindow("Họp nhóm dự án", DateTime.Today.AddDays(2), 15), directory, "dialog-reminder.png", 0, 0);
        var converterHome = new ConverterViewModel();
        converterHome.AcceptFiles([System.IO.Path.Combine(AppContext.BaseDirectory, "QesktopEasy.dll")]);
        await RenderDialogAsync(new ConverterWindow(converterHome), directory, "converter-home.png", 980, 680);
        var converterTool = new ConverterViewModel();
        converterTool.OpenCommand.Execute(converterTool.Groups.SelectMany(g => g.Tools).First(t => t.Tool.Id == "split"));
        await RenderDialogAsync(new ConverterWindow(converterTool), directory, "converter-tool.png", 980, 680);
        await RenderConverterEditingAsync(directory);

        var onboardingVm = new OnboardingViewModel(GraphicsPreset.Medium, GraphicsPreset.Medium, ThemePreference.Dark, true, true, false, "Ctrl+Alt+D", "Ctrl+Alt+Q");
        var onboarding = new OnboardingWindow(onboardingVm);
        await ShowOffscreenAsync(onboarding, 0, 0);
        for (int step = 0; step < OnboardingViewModel.StepCount; step++)
        {
            onboardingVm.Step = step;
            await IdleAsync();
            Save(RenderWindow(onboarding), Path.Combine(directory, $"onboarding-{step + 1}.png"));
        }

        CaptureNative(onboarding, Path.Combine(directory, "onboarding-window.png"));
        onboarding.Close();

        var message = new MessageDialog(Loc.T("Delete_EmptyTitle").Replace("{0}", "Box 2"), Loc.T("Delete_EmptyMessage"), Loc.T("Delete_EmptyConfirm"), Loc.T("Common_Cancel"), false);
        await RenderDialogAsync(message, directory, "dialog-confirm.png", 480, 0);

        string temp = Path.Combine(Path.GetTempPath(), "QesktopEasy.Render." + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var plan = SamplePlan(temp);
            var preview2 = TransferPreviewDialog.CreateForPreview(Loc.T("RestoreAll_Title"), Loc.T("RestoreAll_Message"), plan, Loc.T("RestoreAll_Confirm"), Loc.F("Preview_RenameNote", 1));
            await RenderDialogAsync(preview2, directory, "dialog-preview.png", 720, 560);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        var boxModel = new BoxModel { Name = Loc.T("Box_FirstName") };
        var boxVm = new BoxViewModel(boxModel);
        boxVm.ApplyStyle(custom, accent, true);
        boxVm.LinkOverlay = icons.LinkOverlay;
        boxVm.SyncItems(samples.Take(4).ToList());
        await LoadIconsAsync(boxVm, icons);
        boxModel.StyleOverride = custom;
        var editor = new StyleEditorWindow(new PreviewStyleHost(), boxModel, boxVm);
        await RenderDialogAsync(editor, directory, "dialog-style-editor.png", 560, 780);

        Console.WriteLine($"Rendered UI to {directory}");
    }

    /// <summary>Low / Medium / High side by side on a busy, colourful wallpaper (same box style for all three).</summary>
    private static async Task RenderPresetsAsync(string directory, IconCache icons, Color accent, IReadOnlyList<BoxItem> samples)
    {
        const double boxWidth = 330, boxHeight = 236, pad = 40;
        double width = pad * 4 + boxWidth * 3, height = pad * 2 + boxHeight;
        var wallpaper = SyntheticWallpaper((int)width, (int)height);
        var frost = new FrostedBackdrop();
        frost.UseImage(wallpaper, new PixelRect(0, 0, (int)width, (int)height));
        var canvas = new Canvas { Width = width, Height = height, Background = new ImageBrush(wallpaper) };

        var presets = new[] { GraphicsPreset.Low, GraphicsPreset.Medium, GraphicsPreset.High };
        for (int i = 0; i < presets.Length; i++)
        {
            var graphics = GraphicsPolicy.Resolve(new GraphicsOptions { Preset = presets[i] }, SystemVisualState.Default);
            var vm = new BoxViewModel(new BoxModel { Name = Loc.T("Graphics_" + presets[i]) });
            vm.ApplyStyle(BoxStyle.CreateDefault(ThemeKind.Dark), accent, true, graphics, frost);
            vm.LinkOverlay = icons.LinkOverlay;
            vm.SyncItems(samples.Take(6).ToList());
            await LoadIconsAsync(vm, icons);
            double x = pad + i * (boxWidth + pad), y = pad;
            vm.UpdateFrost(new PixelRect((int)x, (int)y, (int)boxWidth, (int)boxHeight));

            // Same layering as BoxWindow: the shadow layer keeps only what lies outside the box.
            double margin = graphics.Shadow ? Math.Ceiling(graphics.ShadowBlur * 0.75) + 3 : 0;
            var host = new Grid { Width = boxWidth + 2 * margin, Height = boxHeight + 2 * margin };
            if (graphics.Shadow)
            {
                var source = new Border
                {
                    Background = Brushes.Black,
                    CornerRadius = vm.CornerRadius,
                    Margin = new Thickness(margin),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = graphics.ShadowBlur, ShadowDepth = 3, Direction = 270, Opacity = 0.34 },
                };
                var shadow = new Grid
                {
                    Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, host.Width, host.Height)),
                        new RectangleGeometry(new Rect(margin, margin, boxWidth, boxHeight), vm.CornerRadius.TopLeft, vm.CornerRadius.TopLeft)),
                };
                shadow.Children.Add(source);
                host.Children.Add(shadow);
            }

            host.Children.Add(new BoxView { DataContext = vm, Margin = new Thickness(margin) });
            Canvas.SetLeft(host, x - margin);
            Canvas.SetTop(host, y - margin);
            canvas.Children.Add(host);
        }

        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        canvas.UpdateLayout();
        await IdleAsync();
        Save(RenderElement(canvas, null), Path.Combine(directory, "graphics-presets.png"));
    }

    /// <summary>The four widgets with sample data (no network: the forecast is a fixed sample), each in its own window.</summary>
    private static async Task RenderWidgetsAsync(string directory, Color accent)
    {
        var style = BoxStyle.CreateDefault(ThemeKind.Dark);
        var graphics = GraphicsPolicy.Resolve(new GraphicsOptions(), SystemVisualState.Default);
        var host = new NullWidgetHost();
        var now = DateTimeOffset.Now;

        var clock = new ClockWidgetViewModel(new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Clock, ShowSeconds = true });
        var weather = new WeatherWidgetViewModel(new Core.Widgets.WidgetModel
        {
            Kind = Core.Widgets.WidgetKind.Weather, Place = new Core.Widgets.WeatherPlace("Hà Nội", 21.03, 105.85),
        });
        weather.Update(new Services.WeatherStatus(
            new Core.Weather.WeatherNow(27.6, Core.Weather.WeatherCondition.PartlyCloudy, false, 31.2, 24.4, now, now), now.AddMinutes(-12), false, false));
        var note = new NoteWidgetViewModel(
            new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Note, NoteId = "abcd1234" },
            new Core.Widgets.NoteModel { Text = "Mua sữa\nGửi báo cáo quý 3 trước thứ Sáu\nGọi cho Lan" }, host);
        var reminders = new RemindersWidgetViewModel(new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Reminders }, host);
        reminders.Update(
        [
            new Core.Widgets.ReminderModel { Text = "Uống thuốc", DueAt = now.AddHours(-3), MissedAt = now.AddHours(-3), Done = true },
            new Core.Widgets.ReminderModel { Text = "Họp nhóm dự án", DueAt = now.AddMinutes(45) },
            new Core.Widgets.ReminderModel { Text = "Nộp tiền điện", DueAt = now.AddDays(1), Repeat = Core.Widgets.ReminderRepeat.Monthly },
        ]);
        reminders.NewText = "Đón con";
        reminders.Update(
        [
            new Core.Widgets.ReminderModel { Text = "Uống thuốc", DueAt = now.AddHours(-3), MissedAt = now.AddHours(-3), Done = true },
            new Core.Widgets.ReminderModel { Text = "Họp nhóm dự án", DueAt = now.AddMinutes(30), LeadMinutes = 15 },
            new Core.Widgets.ReminderModel { Text = "Nộp tiền điện", DueAt = now.AddDays(1), Repeat = Core.Widgets.ReminderRepeat.Monthly },
        ]);

        var marks = new Core.Calendar.CalendarDocument();
        var today = DateOnly.FromDateTime(DateTime.Today);
        marks.SetMark(today.AddDays(3), "blue", "Sinh nhật mẹ").Yearly = true;
        marks.SetMark(today.AddDays(9), "green", "Họp phụ huynh");
        var calendarGeneral = new CalendarWidgetViewModel(new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Calendar }, () => marks, () => Core.Calendar.Faith.General);
        var calendarCatholic = new CalendarWidgetViewModel(new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Calendar }, () => marks, () => Core.Calendar.Faith.Catholic);
        var calendarLarge = new CalendarWidgetViewModel(new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Calendar }, () => marks, () => Core.Calendar.Faith.General);
        for (int i = 0; i < 3; i++)
        {
            calendarLarge.Calendar.NextCommand.Execute(null); // February 2027: Tết
        }

        var calendarBuddhist = new CalendarWidgetViewModel(new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Calendar }, () => marks, () => Core.Calendar.Faith.Buddhist);
        var noteCalendar = new NoteWidgetViewModel(
            new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Note, NoteId = "abcd5678", ShowCalendar = true },
            new Core.Widgets.NoteModel { Text = "📅 Thứ Hai 10/11/2026: họp giao ban", Color = "green" }, host);
        noteCalendar.SetCalendar(new MonthCalendarViewModel(() => marks, () => Core.Calendar.Faith.General) { ShowDetails = false });
        var converter = new ConverterWidgetViewModel(new Core.Widgets.WidgetModel { Kind = Core.Widgets.WidgetKind.Converter }, host);

        var widgets = new (WidgetViewModel Vm, string File, double W, double H)[]
        {
            (clock, "widget-clock.png", 260, 128),
            (weather, "widget-weather.png", 300, 170),
            (note, "widget-note.png", 260, 230),
            (reminders, "widget-reminders.png", 300, 330),
            (calendarGeneral, "widget-calendar.png", 320, 400),
            (calendarLarge, "widget-calendar-large.png", 640, 660),
            (calendarCatholic, "widget-calendar-catholic.png", 320, 400),
            (calendarBuddhist, "widget-calendar-buddhist.png", 320, 400),
            (noteCalendar, "widget-note-calendar.png", 270, 330),
            (converter, "widget-converter.png", 210, 124),
        };
        foreach (var (vm, file, w, h) in widgets)
        {
            vm.ApplyStyle(style, accent, graphics, null);
            var window = new WidgetWindow(vm, host, graphics);
            await ShowOffscreenAsync(window, w, h);
            var backdrop = new Border
            {
                Padding = new Thickness(20),
                Background = new LinearGradientBrush(Color.FromRgb(0x2D, 0x4A, 0x7A), Color.FromRgb(0xE0, 0x7A, 0x5F), 45),
                Child = new Border { Width = w, Height = h, Background = new VisualBrush((Visual)window.Content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top } },
            };
            backdrop.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            backdrop.Arrange(new Rect(backdrop.DesiredSize));
            backdrop.UpdateLayout();
            await IdleAsync();
            Save(RenderElement(backdrop, null), Path.Combine(directory, file));
            window.Close();
        }
    }

    /// <summary>
    /// The converter's page editor (split, merge, delete) and its previews (output pages, a recognized Word document and
    /// table), on sample PDFs written to a temporary folder that is removed afterwards.
    /// </summary>
    private static async Task RenderConverterEditingAsync(string directory)
    {
        string samples = Path.Combine(Path.GetTempPath(), "QesktopEasy-render-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(samples);
        try
        {
            PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
            string report = SamplePdf(Path.Combine(samples, "Báo cáo quý 3.pdf"), 7, landscapeEvery: 4);
            string annex = SamplePdf(Path.Combine(samples, "Phụ lục.pdf"), 2, landscapeEvery: 0);
            string table = SampleTablePdf(Path.Combine(samples, "Bảng kê kinh phí.pdf"));

            async Task Shot(string toolId, string[] files, Func<ConverterViewModel, Task> act, string file)
            {
                var vm = new ConverterViewModel();
                vm.AcceptFiles(files);
                var window = new ConverterWindow(vm);
                vm.OpenCommand.Execute(vm.Groups.SelectMany(g => g.Tools).First(t => t.Tool.Id == toolId));
                await ShowOffscreenAsync(window, 980, 680);
                for (int i = 0; i < 100 && (vm.PageEditor is null && PageEditorViewModel.ModeFor(toolId) is not null || vm.PageEditor?.Pages.Any(p => p.Thumbnail is null) == true); i++)
                {
                    await Task.Delay(50);
                }

                await act(vm);
                for (int i = 0; i < 200 && vm.IsBusy; i++)
                {
                    await Task.Delay(50);
                }

                if (vm.Preview is OutputPreviewViewModel output)
                {
                    for (int i = 0; i < 100 && (output.Selected?.IsLoading != false || output.Selected.Pages.Count == 0 && output.Selected.IsPdf); i++)
                    {
                        await Task.Delay(50);
                    }
                }

                await Task.Delay(150);
                await IdleAsync();
                Save(RenderWindow(window), Path.Combine(directory, file));
                window.Close();
            }

            await Shot("split", [report], vm =>
            {
                vm.PageEditor!.ToggleCutCommand.Execute(vm.PageEditor.Pages[2]);
                vm.PageEditor.ToggleCutCommand.Execute(vm.PageEditor.Pages[4]);
                return Task.CompletedTask;
            }, "converter-split-editor.png");
            await Shot("merge", [report, annex], vm =>
            {
                var pages = vm.PageEditor!.Pages;
                vm.PageEditor.TurnRightCommand.Execute(pages[3]);
                vm.PageEditor.MoveTo(pages[^1], pages[1]);
                return Task.CompletedTask;
            }, "converter-merge-editor.png");
            await Shot("delete", [report], vm =>
            {
                vm.Pages = "2, 5-6";
                return Task.CompletedTask;
            }, "converter-delete-editor.png");
            await Shot("watermark", [annex], async vm =>
            {
                vm.Text = "BẢN NHÁP";
                await vm.ShowPreviewCommand.ExecuteAsync(null);
            }, "converter-preview-output.png");
            await Shot("ocr2word", [table], vm => vm.ShowPreviewCommand.ExecuteAsync(null), "converter-preview-word.png");
            await Shot("ocr2excel", [table], vm => vm.ShowPreviewCommand.ExecuteAsync(null), "converter-preview-excel.png");
        }
        finally
        {
            try
            {
                Directory.Delete(samples, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static string SamplePdf(string path, int pages, int landscapeEvery)
    {
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var colors = new[] { PdfSharp.Drawing.XColors.SteelBlue, PdfSharp.Drawing.XColors.IndianRed, PdfSharp.Drawing.XColors.SeaGreen, PdfSharp.Drawing.XColors.DarkOrange };
        for (int i = 1; i <= pages; i++)
        {
            var page = doc.AddPage();
            if (landscapeEvery > 0 && i % landscapeEvery == 0)
            {
                page.Orientation = PdfSharp.PageOrientation.Landscape;
            }

            using var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
            var color = colors[(i - 1) % colors.Length];
            gfx.DrawRectangle(new PdfSharp.Drawing.XSolidBrush(color), 40, 40, gfx.PageSize.Width - 80, 70);
            gfx.DrawString(Path.GetFileNameWithoutExtension(path), new PdfSharp.Drawing.XFont("Arial", 22, PdfSharp.Drawing.XFontStyleEx.Bold), PdfSharp.Drawing.XBrushes.White, new PdfSharp.Drawing.XPoint(60, 85));
            gfx.DrawString($"Trang {i}", new PdfSharp.Drawing.XFont("Arial", 64, PdfSharp.Drawing.XFontStyleEx.Bold), new PdfSharp.Drawing.XSolidBrush(color), new PdfSharp.Drawing.XPoint(60, 260));
            for (int line = 0; line < 14; line++)
            {
                gfx.DrawRectangle(PdfSharp.Drawing.XBrushes.LightGray, 60, 320 + line * 26, (gfx.PageSize.Width - 120) * (line % 4 == 3 ? 0.6 : 1), 9);
            }
        }

        doc.Save(path);
        return path;
    }

    private static string SampleTablePdf(string path)
    {
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var page = doc.AddPage();
        using (var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
        {
            var bold = new PdfSharp.Drawing.XFont("Times New Roman", 13, PdfSharp.Drawing.XFontStyleEx.Bold);
            var regular = new PdfSharp.Drawing.XFont("Times New Roman", 13);
            void Center(string text, PdfSharp.Drawing.XFont font, double y) =>
                gfx.DrawString(text, font, PdfSharp.Drawing.XBrushes.Black, new PdfSharp.Drawing.XRect(0, y, page.Width.Point, 20), PdfSharp.Drawing.XStringFormats.Center);
            Center("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", bold, 50);
            Center("Độc lập - Tự do - Hạnh phúc", bold, 70);
            Center("BẢNG KÊ KINH PHÍ HỘI NGHỊ", new PdfSharp.Drawing.XFont("Times New Roman", 16, PdfSharp.Drawing.XFontStyleEx.Bold), 120);
            gfx.DrawString("Kính gửi: Ban Giám đốc công ty. Phòng Hành chính xin báo cáo kinh phí tổ chức hội nghị tổng kết", regular, PdfSharp.Drawing.XBrushes.Black, new PdfSharp.Drawing.XPoint(72, 175));
            gfx.DrawString("năm 2026 của các phòng ban như sau:", regular, PdfSharp.Drawing.XBrushes.Black, new PdfSharp.Drawing.XPoint(72, 193));
            string[][] rows = [["STT", "Phòng ban", "Số người", "Kinh phí (đồng)"], ["1", "Kế toán", "12", "1.500.000"], ["2", "Kinh doanh", "25", "3.250.000"], ["3", "Kỹ thuật", "18", "2.100.000"], ["", "Tổng cộng", "55", "6.850.000"]];
            double[] x = [72, 130, 300, 400];
            for (int r = 0; r < rows.Length; r++)
            {
                for (int c = 0; c < rows[r].Length; c++)
                {
                    gfx.DrawString(rows[r][c], r == 0 || r == rows.Length - 1 ? bold : regular, PdfSharp.Drawing.XBrushes.Black, new PdfSharp.Drawing.XPoint(x[c], 240 + r * 24));
                }
            }

            gfx.DrawString("Người lập bảng", bold, PdfSharp.Drawing.XBrushes.Black, new PdfSharp.Drawing.XPoint(400, 400));
        }

        doc.Save(path);
        return path;
    }

    /// <summary>Quick Launcher, clean-up preview and a suggestion, with sample data (nothing is read from the real Desktop).</summary>
    private static async Task RenderAutomationAsync(string directory, IconCache icons)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var entries = new List<Core.Automation.LauncherEntry>
        {
            new("Notepad.lnk", Path.Combine(windows, "System32", "notepad.exe"), Loc.T("Launcher_FromStart")),
            new("Notepad++.lnk", Path.Combine(windows, "System32", "notepad.exe"), Loc.T("Launcher_FromDesktop")),
            new("Ghi chú cuộc họp.txt", Path.Combine(windows, "win.ini"), Loc.F("Launcher_FromBox", "Tài liệu")),
            new("Nội dung khác.docx", Path.Combine(windows, "win.ini"), Loc.F("Launcher_FromBox", "Công việc")),
        };
        var launcher = new LauncherWindow(entries, icons) { PlaceOnScreen = false };
        await ShowOffscreenAsync(launcher, 0, 0);
        launcher.ShowQuery("no");
        await Task.Delay(400); // icons
        await IdleAsync();
        Save(RenderWindow(launcher), Path.Combine(directory, "launcher.png"));
        launcher.Close();

        var groups = new List<Core.Automation.CleanupGroup>
        {
            new(Core.Automation.ItemCategory.Office, "aaaa0001",
                [new(@"C:\D\Báo cáo quý 3.docx", "Báo cáo quý 3.docx", false), new(@"C:\D\Hợp đồng.pdf", "Hợp đồng.pdf", false)]),
            new(Core.Automation.ItemCategory.Communication, null, [new(@"C:\D\Zalo.lnk", "Zalo.lnk", false)]),
            new(Core.Automation.ItemCategory.Other, null, [new(@"C:\D\Ảnh chuyến đi", "Ảnh chuyến đi", true), new(@"C:\D\video.mp4", "video.mp4", false)]),
        };
        var cleanup = new CleanupPreviewWindow(groups, _ => Loc.T("CategoryBox_Office"));
        await RenderDialogAsync(cleanup, directory, "dialog-cleanup.png", 0, 0);

        var suggestion = new SuggestionWindow(Loc.F("Suggestion_Text", "Báo cáo quý 3.docx", Loc.T("CategoryBox_Office"))) { PlaceOnScreen = false };
        await RenderDialogAsync(suggestion, directory, "suggestion.png", 0, 0);

        // Capture: the options asked before recording and the red indicator (nothing is captured here).
        var monitors = SimpleFences.Shell.DisplayMonitors.GetAll();
        var options = new RecordingOptionsWindow(monitors, 0, 60, true, @"C:\Users\Minh\Videos\Qesktop Easy");
        await RenderDialogAsync(options, directory, "dialog-record.png", 0, 0);
        var indicator = new RecordingIndicatorWindow(monitors[0]) { PlaceOnScreen = false };
        indicator.ShowProgress(TimeSpan.FromSeconds(7), TimeSpan.FromMinutes(1));
        await RenderDialogAsync(indicator, directory, "record-indicator.png", 0, 0);
    }

    private sealed class NullWidgetHost : IWidgetActions, IWidgetWindowHost
    {
        public void NoteEdited(NoteWidgetViewModel note)
        {
        }

        public void AddReminder(string text, DateTimeOffset dueAt, Core.Widgets.ReminderRepeat repeat)
        {
        }

        public void AddReminderWithCustomTime(string text)
        {
        }

        public void CompleteReminder(string id)
        {
        }

        public void DismissReminder(string id)
        {
        }

        public SnapContext GetSnapContext(WidgetViewModel widget, double scale) => new(SnapOptions.None, [], [], 1, 1);

        public void WidgetMoved(WidgetViewModel widget, PixelRect rect)
        {
        }

        public void WidgetResized(WidgetViewModel widget, PixelRect rect)
        {
        }

        public void ShowWidgetMenu(WidgetViewModel widget, Shell.Interop.POINT screenPoint)
        {
        }

        public void ShowDayMenu(WidgetViewModel widget, CalendarDayViewModel day, Shell.Interop.POINT screenPoint)
        {
        }

        public void OpenConverter(IReadOnlyList<string> files)
        {
        }
    }

    /// <summary>A colourful test wallpaper with sharp shapes, so transparency and blur are easy to see.</summary>
    private static BitmapSource SyntheticWallpaper(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1D, 0x35, 0x57), Color.FromRgb(0xE7, 0x6F, 0x51), 20), null, new Rect(0, 0, width, height));
            var colors = new[] { Color.FromRgb(0xF4, 0xA2, 0x61), Color.FromRgb(0x2A, 0x9D, 0x8F), Color.FromRgb(0xE9, 0xC4, 0x6A), Color.FromRgb(0xF1, 0xFA, 0xEE), Color.FromRgb(0x45, 0x7B, 0x9D) };
            var random = new Random(7);
            for (int i = 0; i < 28; i++)
            {
                double r = 18 + random.NextDouble() * 70;
                dc.DrawEllipse(new SolidColorBrush(colors[i % colors.Length]), null, new Point(random.NextDouble() * width, random.NextDouble() * height), r, r);
            }

            var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), 3);
            for (int x = -height; x < width; x += 46)
            {
                dc.DrawLine(pen, new Point(x, height), new Point(x + height, 0));
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static List<BoxItem> SampleItems()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system = Path.Combine(windows, "System32");
        var now = DateTime.UtcNow;
        return
        [
            new BoxItem(Path.Combine(windows, "Web"), "Tài liệu dự án", true, now, 0),
            new BoxItem(Path.Combine(system, "notepad.exe"), "Notepad.lnk", false, now, 0),
            new BoxItem(Path.Combine(windows, "explorer.exe"), "File Explorer.lnk", false, now, 0),
            new BoxItem(Path.Combine(system, "mspaint.exe"), "Paint.lnk", false, now, 0),
            new BoxItem(@"C:\sample\Báo cáo quý 3.docx", "Báo cáo quý 3.docx", false, now, 0),
            new BoxItem(@"C:\sample\Ngân sách 2026.xlsx", "Ngân sách 2026.xlsx", false, now, 0),
            new BoxItem(@"C:\sample\Ảnh chụp màn hình.png", "Ảnh chụp màn hình.png", false, now, 0),
            new BoxItem(@"C:\sample\ghi-chu.txt", "ghi-chu.txt", false, now, 0),
        ];
    }

    private static TransferPlan SamplePlan(string temp)
    {
        var desktop = Directory.CreateDirectory(Path.Combine(temp, "Desktop")).FullName;
        var storage = new BoxStorage(desktop, "Qesktop Easy");
        storage.EnsureRoot("readme");
        var box = BoxModel.Create("Box", new Core.Geometry.PixelRect(0, 0, 300, 200));
        string folder = storage.EnsureBoxFolder(box);
        foreach (var name in new[] { "Báo cáo quý 3.docx", "Ngân sách 2026.xlsx", "Notepad.lnk", "ghi-chu.txt" })
        {
            File.WriteAllText(Path.Combine(folder, name), "x");
        }

        File.WriteAllText(Path.Combine(desktop, "ghi-chu.txt"), "x");
        return new FileTransferService(storage, new NullShortcutWriter()).PlanRestoreToDesktop([folder]);
    }

    private static async Task RenderBoxAsync(
        string directory, string file, BoxStyle style, IReadOnlyList<BoxItem> items, IconCache icons, Color accent, Action<BoxModel> configure,
        double height = 260, Action<BoxViewModel, BoxView>? afterLayout = null)
    {
        var model = new BoxModel();
        configure(model);
        var vm = new BoxViewModel(model);
        vm.ApplyStyle(style, accent, true);
        vm.LinkOverlay = icons.LinkOverlay;
        vm.SyncItems(items);
        await LoadIconsAsync(vm, icons);

        var view = new BoxView { DataContext = vm, Width = 380, Height = height };
        var backdrop = new Border
        {
            Padding = new Thickness(28),
            Background = new LinearGradientBrush(Color.FromRgb(0x2D, 0x4A, 0x7A), Color.FromRgb(0xE0, 0x7A, 0x5F), 45),
            Child = view,
        };
        backdrop.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        backdrop.Arrange(new Rect(backdrop.DesiredSize));
        backdrop.UpdateLayout();
        await IdleAsync();
        if (afterLayout is not null)
        {
            afterLayout(vm, view);
            backdrop.UpdateLayout();
            await IdleAsync();
        }

        Save(RenderElement(backdrop, null), Path.Combine(directory, file));
    }

    private static async Task LoadIconsAsync(BoxViewModel vm, IconCache icons)
    {
        foreach (var item in vm.Items)
        {
            var (image, _) = await icons.GetAsync(item.FullPath, item.Item.LastWriteTimeUtc, (int)(vm.IconSize * Scale), false);
            item.Icon = image;
        }
    }

    private static async Task RenderDialogAsync(Window window, string directory, string file, double width, double height)
    {
        await ShowOffscreenAsync(window, width, height);
        Save(RenderWindow(window), Path.Combine(directory, file));
        CaptureNative(window, Path.Combine(directory, Path.GetFileNameWithoutExtension(file) + "-window.png"));
        window.Close();
    }

    /// <summary>What Windows actually composes for the window, including the caption (PrintWindow, works off-screen).</summary>
    private static void CaptureNative(Window window, string path)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (!GetWindowRect(hwnd, out var r) || r.Right <= r.Left)
        {
            return;
        }

        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var bitmap = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            var hdc = g.GetHdc();
            PrintWindow(hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */);
            g.ReleaseHdc(hdc);
        }

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        bitmap.Dispose();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    private static async Task ShowOffscreenAsync(Window window, double width, double height)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -32000;
        window.Top = -32000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        if (width > 0)
        {
            window.Width = width;
        }

        if (height > 0)
        {
            window.Height = height;
        }

        WindowTheming.MakeNonActivating(window);
        window.Show();
        await IdleAsync();
    }

    private static BitmapSource RenderWindow(Window window) =>
        RenderElement((FrameworkElement)window.Content, window.Background);

    private static BitmapSource RenderElement(FrameworkElement element, Brush? background)
    {
        element.UpdateLayout();
        int w = (int)Math.Ceiling(element.ActualWidth * Scale), h = (int)Math.Ceiling(element.ActualHeight * Scale);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
            if (background is not null)
            {
                dc.DrawRectangle(background, null, rect);
            }

            // Absolute viewbox = the element's own layout rectangle (not the bounds of whatever it draws).
            dc.DrawRectangle(new VisualBrush(element) { Viewbox = rect, ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }, null, rect);
        }

        var bitmap = new RenderTargetBitmap(Math.Max(1, w), Math.Max(1, h), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Save(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static Task IdleAsync() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    private static IEnumerable<T> FindAll<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindAll<T>(child))
            {
                yield return nested;
            }
        }
    }

    private sealed class NullShortcutWriter : IShortcutWriter
    {
        public void CreateShortcut(string shortcutPath, string targetPath)
        {
        }
    }

    private sealed class PreviewStyleHost : IStyleEditorHost
    {
        public BoxStyle DefaultStyle { get; } = BoxStyle.CreateDefault(ThemeKind.Dark);

        public void PreviewBoxStyle(BoxModel box, BoxStyle? styleOverride)
        {
        }

        public void CommitBoxStyle(BoxModel box)
        {
        }

        public void ApplyStyleToAllBoxes(BoxStyle style)
        {
        }
    }

    /// <summary>In-memory host so the Settings window can be rendered without the real configuration.</summary>
    private sealed class PreviewSettingsHost : ISettingsHost
    {
        public AppConfig Config { get; } = new() { Settings = { Language = Loc.Culture.Name } };

        public string StorageFolderPath => @"C:\Users\…\Desktop\Qesktop Easy";

        public string DataFolderPath => @"C:\Users\…\AppData\Local\QesktopEasy";

        public void OnSettingsChanged(SettingsChange change)
        {
        }

        public string ShortcutStatus(string action) => Loc.F("Hotkey_Active", ShortcutActions.Get(Config.Settings, action));

        public void SuspendShortcuts(bool suspended)
        {
        }

        public void OpenLogFolder()
        {
        }

        public void RunOnboarding()
        {
        }

        public HardwareProfile Hardware() => new(4, 8L * 1024 * 1024 * 1024, false);

        public ResourceUsage CurrentUsage() => new(48L * 1024 * 1024, TimeSpan.FromSeconds(3.2), TimeSpan.FromMinutes(95));

        public string DiagnosticsReport() => string.Empty;

        public bool CopyToClipboard(string text) => true;

        public bool CanUndoCleanup => true;

        public void RunCleanup()
        {
        }

        public void UndoCleanup()
        {
        }

        public IReadOnlyList<Core.Automation.ProfileModel> Profiles { get; } =
        [
            new() { Id = "aaaa0001", Name = Loc.T("Profile_Work"), Kind = Core.Automation.ProfileKind.Work },
            new() { Id = "aaaa0002", Name = Loc.T("Profile_Study"), Kind = Core.Automation.ProfileKind.Study },
            new() { Id = "aaaa0003", Name = Loc.T("Profile_Personal"), Kind = Core.Automation.ProfileKind.Personal },
        ];

        public void SwitchProfile(string id)
        {
        }

        public void NewProfile()
        {
        }

        public void RenameProfile(string id)
        {
        }

        public void DeleteProfile(string id)
        {
        }

        public bool CaptureSupported => true;

        public string ScreenshotFolderPath => @"C:\Users\Minh\Pictures\Qesktop Easy";

        public string VideoFolderPath => @"C:\Users\Minh\Videos\Qesktop Easy";

        public bool ChooseCaptureFolder(bool video) => false;

        public void OpenCaptureFolder(bool video)
        {
        }

        public Task<string> TestVideoEncoderAsync() => Task.FromResult(Loc.F("Experimental_EncoderOk", 60, 0.6));

        public bool UpdatesConfigured => true;

        public string UpdateStatus => Loc.F("Update_StatusLast", "0.9.0", new DateTime(2026, 10, 18, 9, 30, 0));

        public Task<string> CheckForUpdatesNowAsync() => Task.FromResult(Loc.F("Update_UpToDate", "0.9.0"));

        public bool IsInstalled => false;

        public string InstallFolder => @"C:\Users\Minh\AppData\Local\Programs\Qesktop Easy";

        public void InstallToThisPc()
        {
        }

        public void AddWidget(Core.Widgets.WidgetKind kind)
        {
        }

        public bool ChooseWeatherPlace() => false;

        public IReadOnlyList<SnapshotInfo> ListSnapshots() =>
        [
            new SnapshotInfo("a", "Bố cục làm việc", SnapshotKind.Manual, DateTimeOffset.Now.AddHours(-2), 4),
            new SnapshotInfo("b", Loc.T("Snapshot_AutoName"), SnapshotKind.Automatic, DateTimeOffset.Now.AddDays(-1), 3),
        ];

        public void SaveSnapshot(string name)
        {
        }

        public void RestoreSnapshot(SnapshotInfo snapshot)
        {
        }

        public void DeleteSnapshot(SnapshotInfo snapshot)
        {
        }

        public void ExportConfiguration()
        {
        }

        public void ImportConfiguration()
        {
        }

        public void RestoreAllToDesktop()
        {
        }

        public void ShowAllHiddenIcons()
        {
        }

        public void ApplyDefaultStyleToAllBoxes()
        {
        }

        public void BringBoxesOnScreen()
        {
        }

        public void OpenStorageFolder()
        {
        }

        public void OpenDataFolder()
        {
        }

        public void ResetEverything()
        {
        }

        public string GraphicsStatus => Loc.F("Graphics_Status", Loc.T("Graphics_Surface_Translucent"), Loc.T("Graphics_AnimationsOn"));

        public GraphicsOptions RecommendedGraphics() => new();
    }
}
