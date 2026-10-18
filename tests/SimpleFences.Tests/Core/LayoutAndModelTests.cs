using System.Globalization;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.Core;

public sealed class LayoutMathTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1040);
    private static readonly PixelRect Second = new(1920, 0, 1280, 1000);

    [Fact]
    public void EnsureVisible_LeavesVisibleBoxAlone()
    {
        var rect = new PixelRect(100, 100, 300, 200);

        Assert.Equal(rect, LayoutMath.EnsureVisible(rect, [Screen], 32, 48));
    }

    [Fact]
    public void EnsureVisible_AcceptsBoxThatSpansTwoMonitors()
    {
        var rect = new PixelRect(1800, 100, 300, 200);

        Assert.Equal(rect, LayoutMath.EnsureVisible(rect, [Screen, Second], 32, 48));
    }

    [Fact]
    public void EnsureVisible_BringsBackBoxFromDisconnectedMonitor()
    {
        var rect = new PixelRect(3500, 300, 300, 200);

        var fixedRect = LayoutMath.EnsureVisible(rect, [Screen], 32, 48);

        Assert.Equal(new PixelRect(1620, 300, 300, 200), fixedRect);
    }

    [Fact]
    public void EnsureVisible_ShrinksBoxLargerThanTheScreen()
    {
        var rect = new PixelRect(-5000, -5000, 4000, 3000);

        var fixedRect = LayoutMath.EnsureVisible(rect, [Screen], 32, 48);

        Assert.Equal(Screen, fixedRect);
    }

    [Fact]
    public void EnsureVisible_TitleAboveScreenIsMovedDown()
    {
        var rect = new PixelRect(100, -150, 300, 200);

        Assert.Equal(0, LayoutMath.EnsureVisible(rect, [Screen], 32, 48).Y);
    }

    [Fact]
    public void Resize_KeepsOppositeEdgeAndMinimumSize()
    {
        var start = new PixelRect(100, 100, 300, 200);

        var smaller = LayoutMath.Resize(start, ResizeEdges.Left | ResizeEdges.Top, 1000, 1000, 120, 60);

        Assert.Equal(start.Right, smaller.Right);
        Assert.Equal(start.Bottom, smaller.Bottom);
        Assert.Equal(120, smaller.Width);
        Assert.Equal(60, smaller.Height);
    }

    [Fact]
    public void SnapMove_SnapsToNearbyBoxEdge_WithGap()
    {
        var other = new PixelRect(100, 100, 200, 200);
        var moving = new PixelRect(305, 140, 150, 100); // 5 px right of other.Right with gap 8 → snaps to 308

        var snapped = LayoutMath.SnapMove(moving, new SnapOptions(false, 8, true, 10, 8), [other], []);

        Assert.Equal(308, snapped.X);
    }

    [Fact]
    public void SnapMove_FallsBackToGrid()
    {
        var moving = new PixelRect(501, 503, 150, 100);

        var snapped = LayoutMath.SnapMove(moving, new SnapOptions(true, 8, true, 10, 8), [], []);

        Assert.Equal(new PixelRect(504, 504, 150, 100), snapped);
    }

    [Fact]
    public void SnapMove_SnapsToScreenEdge()
    {
        var moving = new PixelRect(12, 400, 150, 100);

        var snapped = LayoutMath.SnapMove(moving, new SnapOptions(false, 8, true, 12, 8), [], [Screen]);

        Assert.Equal(8, snapped.X);
    }

    [Fact]
    public void SnapResize_SnapsOnlyTheDraggedEdge()
    {
        var other = new PixelRect(500, 0, 200, 200);
        var rect = new PixelRect(100, 100, 395, 200); // right edge at 495, other.X - gap = 492

        var snapped = LayoutMath.SnapResize(rect, ResizeEdges.Right, new SnapOptions(false, 8, true, 10, 8), [other], [], 120, 60);

        Assert.Equal(100, snapped.X);
        Assert.Equal(492, snapped.Right);
    }

    [Fact]
    public void CascadePosition_AvoidsExistingOrigins()
    {
        var first = LayoutMath.CascadePosition([], Screen, 300, 200, 24, 32);
        var second = LayoutMath.CascadePosition([first], Screen, 300, 200, 24, 32);

        Assert.Equal(new PixelRect(24, 24, 300, 200), first);
        Assert.NotEqual(first.X, second.X);
        Assert.True(Screen.Contains(new PixelPoint(second.Right - 1, second.Bottom - 1)));
    }

    [Fact]
    public void ItemsInside_UsesItemCentre()
    {
        var icons = new[] { new PixelRect(10, 10, 75, 100), new PixelRect(190, 10, 75, 100) };

        var inside = LayoutMath.ItemsInside(new PixelRect(0, 0, 200, 200), icons, r => r);

        Assert.Equal(icons[0], Assert.Single(inside));
    }

    [Fact]
    public void FromPoints_NormalizesAnyDirection()
    {
        Assert.Equal(new PixelRect(10, 20, 90, 80), PixelRect.FromPoints(new(100, 100), new(10, 20)));
    }
}

public sealed class NaturalStringComparerTests
{
    private readonly NaturalStringComparer _comparer = new(CultureInfo.GetCultureInfo("vi-VN"));

    [Theory]
    [InlineData("File 2", "File 10")]
    [InlineData("a", "a1")]
    [InlineData("abc", "ABD")]
    [InlineData("1 report", "a report")]
    [InlineData("Ảnh", "Bình")]
    [InlineData("v1.9", "v1.10")]
    [InlineData("x01", "x001")]
    public void OrdersNaturally(string smaller, string larger)
    {
        Assert.True(_comparer.Compare(smaller, larger) < 0, $"{smaller} < {larger}");
        Assert.True(_comparer.Compare(larger, smaller) > 0, $"{larger} > {smaller}");
    }

    [Fact]
    public void IgnoresCase()
    {
        Assert.Equal(0, _comparer.Compare("Readme.TXT", "readme.txt"));
    }
}

public sealed class ItemSorterTests
{
    private static readonly BoxItem Folder = new("C:\\b\\Zeta", "Zeta", true, new DateTime(2020, 1, 1), 0);
    private static readonly BoxItem Doc = new("C:\\b\\doc 10.docx", "doc 10.docx", false, new DateTime(2024, 5, 1), 10);
    private static readonly BoxItem Doc2 = new("C:\\b\\doc 2.docx", "doc 2.docx", false, new DateTime(2023, 1, 1), 10);
    private static readonly BoxItem Link = new("C:\\b\\App.lnk", "App.lnk", false, new DateTime(2025, 1, 1), 1);

    [Fact]
    public void ByName_FoldersFirst_ThenNatural()
    {
        var sorted = ItemSorter.Sort([Doc, Link, Doc2, Folder], new SortSpec(SortField.Name, false));

        Assert.Equal([Folder, Link, Doc2, Doc], sorted);
    }

    [Fact]
    public void ByDateDescending_NewestFirst_AfterFolders()
    {
        var sorted = ItemSorter.Sort([Doc, Link, Doc2, Folder], new SortSpec(SortField.DateModified, true));

        Assert.Equal([Folder, Link, Doc, Doc2], sorted);
    }

    [Fact]
    public void ByType_GroupsExtensions()
    {
        var sorted = ItemSorter.Sort([Link, Doc, Folder, Doc2], new SortSpec(SortField.Type, false), i => i.Extension);

        Assert.Equal([Folder, Doc2, Doc, Link], sorted);
    }

    [Fact]
    public void ShortcutDisplayName_HidesExtension()
    {
        Assert.Equal("App", Link.DefaultDisplayName);
        Assert.Equal("doc 2.docx", Doc2.DefaultDisplayName);
    }
}

public sealed class BoxStyleTests
{
    [Fact]
    public void Normalize_ClampsAndRepairsValues()
    {
        var style = new BoxStyle
        {
            BackgroundColor = "red",
            BackgroundOpacity = 4,
            CornerRadius = -3,
            BorderThickness = double.NaN,
            IconSize = 500,
            LabelLines = 0,
            TitleMode = (TitleVisibility)42,
        };

        Assert.True(style.Normalize());
        Assert.Equal("#1E1F24", style.BackgroundColor);
        Assert.Equal(1, style.BackgroundOpacity);
        Assert.Equal(0, style.CornerRadius);
        Assert.Equal(1, style.BorderThickness);
        Assert.Equal(BoxStyle.MaxIconSize, style.IconSize);
        Assert.Equal(1, style.LabelLines);
        Assert.Equal(TitleVisibility.Always, style.TitleMode);
        Assert.False(style.Normalize());
    }

    [Fact]
    public void ApplyThemeColors_KeepsSizes()
    {
        var style = BoxStyle.CreateDefault(ThemeKind.Dark);
        style.IconSize = 64;

        style.ApplyThemeColors(ThemeKind.Light);

        Assert.Equal(64, style.IconSize);
        Assert.Equal("#1B1B1F", style.TextColor);
    }

    [Theory]
    [InlineData("#00ff7F", true)]
    [InlineData("#00ff7", false)]
    [InlineData("00ff7f0", false)]
    [InlineData("#GG0000", false)]
    [InlineData(null, false)]
    public void TryParseColor(string? value, bool ok)
    {
        Assert.Equal(ok, BoxStyle.TryParseColor(value, out _, out _, out _));
    }
}

public sealed class ConfigValidatorTests
{
    [Fact]
    public void RepairsDuplicateIdsSharedFoldersAndUnsafeNames()
    {
        var config = new AppConfig
        {
            Boxes =
            [
                new BoxModel { Id = "aaaa1111", Name = "  ", FolderName = "Box_aaaa1111", Bounds = new(0, 0, 10, 10) },
                new BoxModel { Id = "aaaa1111", Name = "Two", FolderName = "Box_aaaa1111", Bounds = new(0, 0, 300, 200) },
                new BoxModel { Id = "zz!", Name = "Three", FolderName = "..\\..\\Windows", Bounds = new(0, 0, 300, 200) },
            ],
        };

        var fixes = ConfigValidator.Normalize(config);

        Assert.NotEmpty(fixes);
        Assert.Equal(3, config.Boxes.Select(b => b.Id).Distinct().Count());
        Assert.Equal(3, config.Boxes.Select(b => b.FolderName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(config.Boxes, b => Assert.True(ConfigValidator.IsSafeFolderName(b.FolderName)));
        Assert.Equal("Box", config.Boxes[0].Name);
        Assert.True(config.Boxes[0].Bounds.Width >= ConfigValidator.MinBoxWidth);
        Assert.Equal("Box_aaaa1111", config.Boxes[0].FolderName); // the first owner keeps its folder (and its files)
    }

    [Fact]
    public void RepairsSettings()
    {
        var config = new AppConfig();
        config.Settings.GridSize = 0;
        config.Settings.StorageFolderName = "..";
        config.Settings.ToggleHotkey = new HotkeySetting { Key = "Ctrl", Control = true };

        ConfigValidator.Normalize(config);

        Assert.Equal(4, config.Settings.GridSize);
        Assert.Equal(GlobalSettings.DefaultStorageFolderName, config.Settings.StorageFolderName);
        Assert.Equal("D", config.Settings.ToggleHotkey.Key);
    }

    [Theory]
    [InlineData("Box_1234abcd", true)]
    [InlineData("SimpleFences (2)", true)]
    [InlineData("..", false)]
    [InlineData("a\\b", false)]
    [InlineData("trailing.", false)]
    [InlineData("", false)]
    public void IsSafeFolderName(string name, bool expected)
    {
        Assert.Equal(expected, ConfigValidator.IsSafeFolderName(name));
    }

    [Fact]
    public void HotkeyToString()
    {
        Assert.Equal("Ctrl+Alt+D", new HotkeySetting().ToString());
        Assert.False(new HotkeySetting { Control = false, Alt = false, Key = "D" }.IsValid());
        Assert.True(HotkeySetting.IsValidKey("F12"));
        Assert.False(HotkeySetting.IsValidKey("F13"));
    }
}

public sealed class LayoutReconcilerTests
{
    [Fact]
    public void KeepsCurrentBoxesThatStillHoldFiles()
    {
        var withFiles = BoxModel.Create("Files", new(0, 0, 300, 200));
        var empty = BoxModel.Create("Empty", new(0, 0, 300, 200));
        var shared = BoxModel.Create("Shared", new(0, 0, 300, 200));
        var incomingShared = shared.Clone();
        incomingShared.Bounds = new(500, 500, 300, 200);

        var result = LayoutReconciler.Apply([withFiles, empty, shared], [incomingShared], b => b.FolderName == withFiles.FolderName);

        Assert.Equal(2, result.Boxes.Count);
        Assert.Contains(result.Boxes, b => b.FolderName == withFiles.FolderName);
        Assert.Equal(new PixelRect(500, 500, 300, 200), result.Boxes.Single(b => b.FolderName == shared.FolderName).Bounds);
        Assert.Equal(withFiles.FolderName, Assert.Single(result.KeptBecauseNotEmpty).FolderName);
    }
}
