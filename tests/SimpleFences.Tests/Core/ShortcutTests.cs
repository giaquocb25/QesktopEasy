using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.Core;

public sealed class HotkeyConflictTests
{
    private static HotkeySetting Key(string text)
    {
        var parts = text.Split('+');
        return new HotkeySetting
        {
            Control = parts.Contains("Ctrl"),
            Alt = parts.Contains("Alt"),
            Shift = parts.Contains("Shift"),
            Windows = parts.Contains("Win"),
            Key = parts[^1],
        };
    }

    [Theory]
    [InlineData("Ctrl+Alt+D", HotkeyConflict.None)]
    [InlineData("Ctrl+Alt+Q", HotkeyConflict.None)]
    [InlineData("Ctrl+Shift+Alt+B", HotkeyConflict.None)]
    [InlineData("Ctrl+F5", HotkeyConflict.None)]
    [InlineData("Alt+F4", HotkeyConflict.Windows)]
    [InlineData("Alt+F9", HotkeyConflict.Windows)]
    [InlineData("Ctrl+Alt+F4", HotkeyConflict.Windows)]
    [InlineData("Shift+F10", HotkeyConflict.Windows)]
    [InlineData("Win+E", HotkeyConflict.WindowsKey)]
    [InlineData("Ctrl+C", HotkeyConflict.CommonApplication)]
    [InlineData("Ctrl+S", HotkeyConflict.CommonApplication)]
    [InlineData("Ctrl+Shift+T", HotkeyConflict.CommonApplication)]
    [InlineData("Ctrl+1", HotkeyConflict.CommonApplication)]
    [InlineData("Alt+F", HotkeyConflict.CommonApplication)] // the letter F (a menu key), not a function key
    [InlineData("Shift+A", HotkeyConflict.CommonApplication)]
    public void Check(string hotkey, HotkeyConflict expected)
    {
        Assert.Equal(expected, HotkeyConflicts.Check(Key(hotkey)));
    }

    [Fact]
    public void TurnedOff_HasNoConflict()
    {
        var off = new HotkeySetting { Control = false, Alt = false, Key = string.Empty };

        Assert.Equal(HotkeyConflict.None, HotkeyConflicts.Check(off, [off]));
    }

    [Fact]
    public void Duplicate_IsReportedFirst_AndIgnoresTurnedOffShortcuts()
    {
        var off = new HotkeySetting { Key = string.Empty };

        Assert.Equal(HotkeyConflict.Duplicate, HotkeyConflicts.Check(Key("Ctrl+C"), [Key("Ctrl+C")]));
        Assert.Equal(HotkeyConflict.None, HotkeyConflicts.Check(Key("Ctrl+Alt+D"), [off, Key("Ctrl+Alt+Q")]));
    }
}

public sealed class ShortcutActionTests
{
    [Fact]
    public void EveryAction_HasAValidDistinctDefault_AndRoundTrips()
    {
        var settings = new GlobalSettings();
        var defaults = ShortcutActions.All.Select(ShortcutActions.Default).Where(d => d.Key.Length > 0).ToList(); // some start turned off

        Assert.All(defaults, d => Assert.True(d.IsValid()));
        Assert.Equal(defaults.Count, defaults.Select(d => d.ToString()).Distinct().Count());
        Assert.All(defaults, d => Assert.Equal(HotkeyConflict.None, HotkeyConflicts.Check(d)));
        foreach (string action in ShortcutActions.All)
        {
            Assert.Equal(ShortcutActions.Default(action).ToString(), ShortcutActions.Get(settings, action).ToString());
            var custom = new HotkeySetting { Shift = true, Key = "F7" };
            ShortcutActions.Set(settings, action, custom);
            Assert.Same(custom, ShortcutActions.Get(settings, action));
        }
    }

    [Fact]
    public void UnknownAction_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ShortcutActions.Get(new GlobalSettings(), "nope"));
    }

    [Fact]
    public void Clone_CopiesTheQuickActionsShortcut()
    {
        var settings = new GlobalSettings();
        var copy = settings.Clone();
        copy.QuickActionsHotkey.Key = "Z";

        Assert.Equal("Q", settings.QuickActionsHotkey.Key);
    }

    [Fact]
    public void Validator_ResetsInvalidShortcuts()
    {
        var config = new AppConfig();
        config.Settings.QuickActionsHotkey = new HotkeySetting { Control = false, Alt = false, Key = "Q" }; // no modifier
        config.Settings.ToggleHotkey = null!;

        var fixes = ConfigValidator.Normalize(config);

        Assert.Equal("Ctrl+Alt+Q", config.Settings.QuickActionsHotkey.ToString());
        Assert.Equal("Ctrl+Alt+D", config.Settings.ToggleHotkey.ToString());
        Assert.Contains("hotkey reset", fixes);
        Assert.Contains($"hotkey {ShortcutActions.QuickActions} reset", fixes);
    }

    [Fact]
    public void Validator_ResolvesDuplicates_FirstActionKeepsTheCombination()
    {
        var config = new AppConfig();
        config.Settings.ToggleHotkey = new HotkeySetting { Key = "Q" }; // Ctrl+Alt+Q, the Quick Actions default

        var fixes = ConfigValidator.Normalize(config);

        Assert.Equal("Ctrl+Alt+Q", config.Settings.ToggleHotkey.ToString());
        Assert.Equal(string.Empty, config.Settings.QuickActionsHotkey.Key); // its default is taken: turned off
        Assert.Contains($"hotkey {ShortcutActions.QuickActions} duplicate turned off", fixes);
    }

    [Fact]
    public void Validator_GivesADuplicateItsDefaultWhenThatIsFree()
    {
        var config = new AppConfig();
        config.Settings.ToggleHotkey = new HotkeySetting { Key = "K" };
        config.Settings.QuickActionsHotkey = new HotkeySetting { Key = "K" };

        ConfigValidator.Normalize(config);

        Assert.Equal("Ctrl+Alt+K", config.Settings.ToggleHotkey.ToString());
        Assert.Equal("Ctrl+Alt+Q", config.Settings.QuickActionsHotkey.ToString());
    }
}

public sealed class StarterPositionTests
{
    private static bool Overlap(PixelRect a, PixelRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    [Fact]
    public void BoxesStartTopRight_SideBySide()
    {
        var area = new PixelRect(0, 0, 1920, 1040);

        var boxes = LayoutMath.StarterPositions(area, 3, 300, 220, 24, 16);

        Assert.Equal(3, boxes.Count);
        Assert.Equal(area.Right - 24, boxes[0].Right);
        Assert.All(boxes, b => Assert.Equal(24, b.Y));
        Assert.Equal(boxes[0].X, boxes[1].Right + 16);
        Assert.Equal(boxes[1].X, boxes[2].Right + 16);
    }

    [Fact]
    public void FullRow_WrapsBelow_WithoutOverlap()
    {
        var narrow = new PixelRect(100, 50, 700, 600); // two boxes per row, two rows fit

        var boxes = LayoutMath.StarterPositions(narrow, 4, 300, 220, 24, 16);

        Assert.Equal(boxes[0].Y + 220 + 16, boxes[2].Y);
        for (int i = 0; i < boxes.Count; i++)
        {
            for (int j = i + 1; j < boxes.Count; j++)
            {
                Assert.False(Overlap(boxes[i], boxes[j]), $"{boxes[i]} overlaps {boxes[j]}");
            }
        }
    }

    [Fact]
    public void TooManyBoxes_StillStayInsideTheWorkArea()
    {
        var narrow = new PixelRect(100, 50, 700, 600);

        var boxes = LayoutMath.StarterPositions(narrow, 7, 300, 220, 24, 16);

        Assert.All(boxes, b => Assert.True(b.X >= narrow.X && b.Right <= narrow.Right && b.Y >= narrow.Y && b.Bottom <= narrow.Bottom, b.ToString()));
    }

    [Fact]
    public void TinyWorkArea_ShrinksTheBoxes()
    {
        var tiny = new PixelRect(0, 0, 200, 150);

        var boxes = LayoutMath.StarterPositions(tiny, 2, 300, 220, 10, 8);

        Assert.All(boxes, b => Assert.True(b.Width <= 180 && b.Height <= 130 && b.X >= 0 && b.Y >= 0, b.ToString()));
    }
}
