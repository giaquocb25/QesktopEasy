using SimpleFences.App.Infrastructure;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Capture;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.Tests.Core;

public sealed class CaptureMathTests
{
    private static readonly PixelRect Left = new(0, 0, 1920, 1080);
    private static readonly PixelRect Right = new(1920, 0, 2560, 1440);

    [Fact]
    public void PickMonitor_TakesTheMonitorHoldingMostOfTheSelection()
    {
        var monitors = new[] { Left, Right };

        Assert.Equal(0, CaptureMath.PickMonitor(new PixelRect(100, 100, 400, 300), monitors));
        Assert.Equal(1, CaptureMath.PickMonitor(new PixelRect(1800, 100, 600, 300), monitors)); // 120 px left, 480 px right
        Assert.Equal(0, CaptureMath.PickMonitor(new PixelRect(1500, 100, 600, 300), monitors));
        Assert.Equal(-1, CaptureMath.PickMonitor(new PixelRect(-900, -900, 100, 100), monitors));
    }

    [Fact]
    public void RegionInMonitor_IsRelativeToTheMonitorAndClipped()
    {
        Assert.Equal(new PixelRect(80, 100, 600, 300), CaptureMath.RegionInMonitor(new PixelRect(2000, 100, 600, 300), Right));
        Assert.Equal(new PixelRect(0, 100, 480, 300), CaptureMath.RegionInMonitor(new PixelRect(1800, 100, 600, 300), Right));
        Assert.Equal(Left, CaptureMath.RegionInMonitor(new PixelRect(-50, -50, 3000, 3000), Left)); // whole monitor
        Assert.Null(CaptureMath.RegionInMonitor(new PixelRect(5000, 0, 10, 10), Right));
    }

    [Fact]
    public void RegionInMonitor_HandlesMonitorsLeftOfAndAboveThePrimary()
    {
        var upperLeft = new PixelRect(-1280, -1024, 1280, 1024);

        Assert.Equal(new PixelRect(280, 24, 200, 100), CaptureMath.RegionInMonitor(new PixelRect(-1000, -1000, 200, 100), upperLeft));
    }

    [Fact]
    public void FileNames_UseTimeOrNumbers_WithoutForbiddenCharacters()
    {
        var now = new DateTime(2026, 10, 18, 14, 5, 33);

        Assert.Equal("Ảnh chụp 2026-10-18 14.05.33.png", CaptureMath.FileName("Ảnh chụp", ".png", now, true, 0));
        Assert.Equal("Ảnh chụp 0007.jpg", CaptureMath.FileName("Ảnh chụp", ".jpg", now, false, 7));
        Assert.DoesNotContain(':', CaptureMath.FileName("Video", ".mp4", now, true, 0));
    }

    [Fact]
    public void NextFreePath_NeverReusesAnExistingName()
    {
        var now = new DateTime(2026, 10, 18, 14, 5, 33);
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(@"C:\P", "Ảnh chụp 2026-10-18 14.05.33.png"),
            Path.Combine(@"C:\P", "Ảnh chụp 2026-10-18 14.05.33 (2).png"),
            Path.Combine(@"C:\P", "Ảnh chụp 0001.png"),
        };

        Assert.Equal(Path.Combine(@"C:\P", "Ảnh chụp 2026-10-18 14.05.33 (3).png"),
            CaptureMath.NextFreePath(@"C:\P", "Ảnh chụp", ".png", now, true, existing.Contains));
        Assert.Equal(Path.Combine(@"C:\P", "Ảnh chụp 0002.png"),
            CaptureMath.NextFreePath(@"C:\P", "Ảnh chụp", ".png", now, false, existing.Contains));
        Assert.Equal(Path.Combine(@"C:\P", "Video 2026-10-18 14.05.33.mp4"),
            CaptureMath.NextFreePath(@"C:\P", "Video", ".mp4", now, true, existing.Contains));
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(120, 120)]
    [InlineData(180, 180)]
    [InlineData(181, 60)]
    [InlineData(3600, 60)]
    [InlineData(0, 60)]
    [InlineData(-5, 60)]
    public void RecordingLimit_IsOneOfTheOfferedLengths_AtMostThreeMinutes(int seconds, int expected)
    {
        Assert.Equal(expected, CaptureMath.NormalizeLimit(seconds));
        Assert.True(CaptureMath.RecordingLimits.Max() <= 180);
    }

    [Fact]
    public void Progress_And_EvenSizes()
    {
        Assert.Equal("0:07 / 1:00", CaptureMath.FormatProgress(TimeSpan.FromSeconds(7.9), TimeSpan.FromMinutes(1)));
        Assert.Equal("2:05", CaptureMath.Format(TimeSpan.FromSeconds(125)));
        Assert.Equal("0:00", CaptureMath.Format(TimeSpan.FromSeconds(-3)));
        Assert.Equal((1920, 1080), CaptureMath.EvenSize(1920, 1080));
        Assert.Equal((1366, 768), CaptureMath.EvenSize(1367, 769));
        Assert.Equal(30, CaptureMath.NormalizeFrameRate(60));
        Assert.Equal(15, CaptureMath.NormalizeFrameRate(15));
    }
}

public sealed class CaptureSettingsTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Defaults_AreSafe_NothingStartsByItself()
    {
        var settings = new GlobalSettings();

        Assert.Equal(ScreenshotFormat.Png, settings.ScreenshotFormat);
        Assert.Equal(60, settings.RecordingLimitSeconds);
        Assert.Equal(string.Empty, settings.ScreenshotFolder);
        Assert.Equal(string.Empty, settings.VideoFolder);
        Assert.Equal(string.Empty, settings.ScreenshotHotkey.Key); // no global shortcut until the user picks one
        Assert.Equal(string.Empty, settings.RecordHotkey.Key);
    }

    [Fact]
    public void Validator_RepairsBadCaptureValues()
    {
        var config = new AppConfig();
        config.Settings.RecordingLimitSeconds = 600;
        config.Settings.RecordingFrameRate = 144;
        config.Settings.ScreenshotFormat = (ScreenshotFormat)42;
        config.Settings.ScreenshotFolder = @"relative\folder";
        config.Settings.VideoFolder = null!;

        var fixes = ConfigValidator.Normalize(config);

        Assert.Equal(60, config.Settings.RecordingLimitSeconds);
        Assert.Equal(30, config.Settings.RecordingFrameRate);
        Assert.Equal(ScreenshotFormat.Png, config.Settings.ScreenshotFormat);
        Assert.Equal(string.Empty, config.Settings.ScreenshotFolder);
        Assert.Equal(string.Empty, config.Settings.VideoFolder);
        Assert.Contains("recording limit reset", fixes);
    }

    [Fact]
    public void Validator_KeepsAFullFolderPath()
    {
        var config = new AppConfig();
        config.Settings.ScreenshotFolder = @"D:\Ảnh chụp";

        ConfigValidator.Normalize(config);

        Assert.Equal(@"D:\Ảnh chụp", config.Settings.ScreenshotFolder);
    }

    [Fact]
    public void CaptureShortcuts_AreRegisteredActions_AndRoundTrip()
    {
        var settings = new GlobalSettings();
        Assert.Contains(ShortcutActions.Screenshot, ShortcutActions.All);
        Assert.Contains(ShortcutActions.ScreenRecord, ShortcutActions.All);

        ShortcutActions.Set(settings, ShortcutActions.Screenshot, new HotkeySetting { Key = "S" });
        Assert.Equal("Ctrl+Alt+S", ShortcutActions.Get(settings, ShortcutActions.Screenshot).ToString());
        Assert.Equal("Ctrl+Alt+S", settings.Clone().ScreenshotHotkey.ToString());
        Assert.NotSame(settings.ScreenshotHotkey, settings.Clone().ScreenshotHotkey);
    }

    [Fact]
    public void DuplicateCaptureShortcut_IsTurnedOff()
    {
        var config = new AppConfig();
        config.Settings.RecordHotkey = new HotkeySetting { Key = "D" }; // same as Ctrl+Alt+D (show/hide boxes)

        ConfigValidator.Normalize(config);

        Assert.Equal(string.Empty, config.Settings.RecordHotkey.Key);
        Assert.Equal("Ctrl+Alt+D", config.Settings.ToggleHotkey.ToString());
    }

    [Fact]
    public void CaptureSettings_SurviveSaveAndLoad()
    {
        var paths = new AppPaths(_temp.Combine("data"));
        var config = new AppConfig();
        config.Settings.ScreenshotFormat = ScreenshotFormat.Jpeg;
        config.Settings.RecordingLimitSeconds = 180;
        config.Settings.RecordCursor = false;
        config.Settings.TimestampFileNames = false;
        config.Settings.VideoFolder = @"E:\Video quay";
        config.Settings.RecordHotkey = new HotkeySetting { Key = "R" };
        new ConfigStore(paths).Save(config);

        var loaded = new ConfigStore(paths).Load().Config.Settings;

        Assert.Equal(ScreenshotFormat.Jpeg, loaded.ScreenshotFormat);
        Assert.Equal(180, loaded.RecordingLimitSeconds);
        Assert.False(loaded.RecordCursor);
        Assert.False(loaded.TimestampFileNames);
        Assert.Equal(@"E:\Video quay", loaded.VideoFolder);
        Assert.Equal("Ctrl+Alt+R", loaded.RecordHotkey.ToString());
        Assert.Contains("\"screenshotFormat\": \"jpeg\"", File.ReadAllText(paths.ConfigFile), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TestCaptureCommand_TakesTheOutputFolder()
    {
        var options = CommandLineOptions.Parse(["--test-capture", @"C:\out"]);

        Assert.Equal(StartupCommand.TestCapture, options.Command);
        Assert.Equal(@"C:\out", options.Directory);
    }

    [Fact]
    public void CapturePageIsBasic_ExperimentalIsAdvanced()
    {
        Assert.Contains(SettingsPage.Capture, SettingsNavigation.Basic);
        Assert.Contains(SettingsPage.Experimental, SettingsNavigation.Advanced);
        Assert.Equal(SettingsPage.Appearance, SettingsNavigation.Visible(SettingsPage.Experimental, showAdvanced: false));
    }
}
