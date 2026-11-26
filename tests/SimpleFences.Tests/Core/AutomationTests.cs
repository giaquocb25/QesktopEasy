using SimpleFences.Core.Automation;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;
using SimpleFences.Core.Widgets;

namespace SimpleFences.Tests.Core;

public sealed class ItemClassifierTests
{
    [Theory]
    [InlineData("Báo cáo quý 3.docx", null, ItemCategory.Office)]
    [InlineData("Ngân sách.XLSX", null, ItemCategory.Office)]
    [InlineData("Hợp đồng.pdf", null, ItemCategory.Office)]
    [InlineData("main.py", null, ItemCategory.Development)]
    [InlineData("App.sln", null, ItemCategory.Development)]
    [InlineData("Máy chủ công ty.rdp", null, ItemCategory.Work)]
    [InlineData("ảnh.png", null, ItemCategory.Other)]
    [InlineData("nhạc.mp3", null, ItemCategory.Other)]
    [InlineData("Zalo.lnk", @"C:\Users\x\AppData\Local\Programs\Zalo\Zalo.exe", ItemCategory.Communication)]
    [InlineData("Visual Studio Code.lnk", @"C:\Program Files\Microsoft VS Code\Code.exe", ItemCategory.Development)]
    [InlineData("Word.lnk", @"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE", ItemCategory.Office)]
    [InlineData("Liên Minh.lnk", @"D:\Garena\Games\32775\Client.exe", ItemCategory.Gaming)]
    [InlineData("Some Game.lnk", @"D:\SteamLibrary\steamapps\common\Game\game.exe", ItemCategory.Gaming)]
    [InlineData("Google Chrome.lnk", @"C:\Program Files\Google\Chrome\Application\chrome.exe", ItemCategory.Utilities)]
    [InlineData("Báo cáo.lnk", @"D:\Docs\Báo cáo.docx", ItemCategory.Office)]
    [InlineData("Discord.lnk", null, ItemCategory.Communication)]
    [InlineData("Unknown Tool.lnk", @"C:\Tools\thing.exe", ItemCategory.Utilities)]
    [InlineData("Dota 2.url", "steam://rungameid/570", ItemCategory.Gaming)]
    [InlineData("Trang tin.url", "https://example.com", ItemCategory.Utilities)]
    [InlineData("setup.exe", null, ItemCategory.Utilities)]
    public void Classify(string name, string? target, ItemCategory expected)
    {
        Assert.Equal(expected, ItemClassifier.Classify(name, false, target));
    }

    [Fact]
    public void Folders_AreOther()
    {
        Assert.Equal(ItemCategory.Other, ItemClassifier.Classify("Dự án.docx", true));
    }

    [Theory]
    [InlineData("Tài liệu", ItemCategory.Office)]
    [InlineData("TÀI LIỆU học tập", ItemCategory.Office)]
    [InlineData("Ứng dụng", ItemCategory.Utilities)]
    [InlineData("Apps", ItemCategory.Utilities)]
    [InlineData("Trò chơi", ItemCategory.Gaming)]
    [InlineData("Games", ItemCategory.Gaming)]
    [InlineData("Công việc", ItemCategory.Work)]
    [InlineData("Documents", ItemCategory.Office)]
    [InlineData("Box 3", null)]
    [InlineData("Thư mục", null)]
    public void BoxNames(string name, ItemCategory? expected)
    {
        Assert.Equal(expected, ItemClassifier.FromBoxName(name));
    }

    [Theory]
    [InlineData("~$Báo cáo.docx", true)]
    [InlineData("desktop.ini", true)]
    [InlineData("phim.mp4.crdownload", true)]
    [InlineData("tải.part", true)]
    [InlineData(".hidden", true)]
    [InlineData("Báo cáo.docx", false)]
    public void Ignored(string name, bool expected)
    {
        Assert.Equal(expected, ItemClassifier.IsIgnored(name));
    }
}

public sealed class LauncherSearchTests
{
    private static readonly LauncherEntry[] Entries =
    [
        new("Visual Studio Code.lnk", @"C:\Start\Visual Studio Code.lnk", "Start"),
        new("Báo cáo quý 3.docx", @"C:\Box\Báo cáo quý 3.docx", "Box"),
        new("Zalo.lnk", @"C:\Desktop\Zalo.lnk", "Desktop"),
        new("Google Chrome.lnk", @"C:\Start\Google Chrome.lnk", "Start"),
        new("Notepad.lnk", @"C:\Start\Notepad.lnk", "Start"),
        new("Notepad++.lnk", @"C:\Start\Notepad++.lnk", "Start"),
        new("Zalo.lnk", @"C:\Desktop\Zalo.lnk", "Box"), // same path twice: listed once
    ];

    [Fact]
    public void AccentsAndCaseAreIgnored()
    {
        Assert.Equal(@"C:\Box\Báo cáo quý 3.docx", LauncherSearch.Rank("bao cao", Entries).First().Path);
        Assert.Equal(@"C:\Box\Báo cáo quý 3.docx", LauncherSearch.Rank("QUÝ", Entries).First().Path);
    }

    [Fact]
    public void Prefix_BeatsWord_BeatsContains_BeatsInitials()
    {
        Assert.Equal("Notepad.lnk", LauncherSearch.Rank("notepad", Entries).First().Name); // exact before longer prefix
        Assert.Equal("Google Chrome.lnk", LauncherSearch.Rank("chrome", Entries).First().Name);
        Assert.Equal("Visual Studio Code.lnk", LauncherSearch.Rank("vsc", Entries).Single().Name);
        Assert.Equal("Visual Studio Code.lnk", LauncherSearch.Rank("stu co", Entries).Single().Name);
    }

    [Fact]
    public void Duplicates_AndEmptyQueries()
    {
        Assert.Single(LauncherSearch.Rank("zalo", Entries));
        Assert.Empty(LauncherSearch.Rank("", Entries));
        Assert.Empty(LauncherSearch.Rank("   ", Entries));
        Assert.Empty(LauncherSearch.Rank("xyz", Entries));
    }

    [Theory]
    [InlineData("word", "microsoft word", 600)]
    [InlineData("micro", "microsoft word", 800)]
    [InlineData("soft", "microsoft word", 400)]
    [InlineData("mw", "microsoft word", 300)]
    [InlineData("x", "microsoft word", 0)]
    public void Scores(string query, string name, int expected)
    {
        Assert.Equal(expected, LauncherSearch.Score(query, name));
    }
}

public sealed class CleanupPlannerTests
{
    [Fact]
    public void GroupsByKind_UsesMatchingBoxes_AndSkipsTemporaryFiles()
    {
        var desktop = new[]
        {
            new DesktopEntry(@"C:\D\a.docx", "a.docx", false),
            new DesktopEntry(@"C:\D\b.pdf", "b.pdf", false),
            new DesktopEntry(@"C:\D\Zalo.lnk", "Zalo.lnk", false, @"C:\Zalo\Zalo.exe"),
            new DesktopEntry(@"C:\D\~$a.docx", "~$a.docx", false),
            new DesktopEntry(@"C:\D\Ảnh", "Ảnh", true),
        };
        var boxes = new[]
        {
            new BoxTarget("11111111", "Tài liệu", null),          // guessed from the name
            new BoxTarget("22222222", "Box 2", ItemCategory.Other), // set by the user
        };

        var groups = CleanupPlanner.Plan(desktop, boxes);

        var office = groups.Single(g => g.Category == ItemCategory.Office);
        Assert.Equal("11111111", office.BoxId);
        Assert.Equal(["a.docx", "b.pdf"], office.Items.Select(i => i.Name));
        Assert.Equal("22222222", groups.Single(g => g.Category == ItemCategory.Other).BoxId);
        var communication = groups.Single(g => g.Category == ItemCategory.Communication);
        Assert.True(communication.NeedsNewBox);
        Assert.DoesNotContain(groups.SelectMany(g => g.Items), i => i.Name.StartsWith("~$"));
    }

    [Fact]
    public void ExplicitCategory_WinsOverName()
    {
        var boxes = new[] { new BoxTarget("1", "Trò chơi", ItemCategory.Office), new BoxTarget("2", "Games", null) };

        Assert.Equal("2", CleanupPlanner.FindBox(boxes, ItemCategory.Gaming)?.BoxId);
        Assert.Equal("1", CleanupPlanner.FindBox(boxes, ItemCategory.Office)?.BoxId);
        Assert.Null(CleanupPlanner.FindBox(boxes, ItemCategory.Development));
    }
}

public sealed class ProfileTests
{
    private static AppConfig Config()
    {
        var config = new AppConfig();
        config.Boxes.Add(new BoxModel { Id = "aaaa0001", Name = "Work", Bounds = new PixelRect(0, 0, 300, 200) });
        config.Boxes.Add(new BoxModel { Id = "aaaa0002", Name = "Games", Bounds = new PixelRect(400, 0, 300, 200) });
        config.Widgets.Add(new WidgetModel { Id = "cccc0001", Kind = WidgetKind.Clock, Bounds = new PixelRect(0, 300, 200, 100) });
        return config;
    }

    [Fact]
    public void Switching_SavesTheCurrentArrangement_AndRestoresTheOther()
    {
        var config = Config();
        var profiles = Profiles.CreateDefaults(config, k => k.ToString());
        config.Settings.Profiles = profiles;
        config.Settings.ActiveProfileId = profiles[2].Id; // Personal
        var work = profiles[0];

        Profiles.Switch(config, work);
        config.Boxes[1].IsHidden = true;                        // in Work: hide the games
        config.Boxes[0].Bounds = new PixelRect(10, 10, 500, 400); // and enlarge the work box
        Profiles.Switch(config, profiles[2]);                    // back to Personal

        Assert.False(config.Boxes[1].IsHidden);
        Assert.Equal(new PixelRect(0, 0, 300, 200), config.Boxes[0].Bounds);
        Profiles.Switch(config, work);
        Assert.True(config.Boxes[1].IsHidden);
        Assert.Equal(new PixelRect(10, 10, 500, 400), config.Boxes[0].Bounds);
        Assert.Equal(work.Id, config.Settings.ActiveProfileId);
    }

    [Fact]
    public void BoxesTheProfileDoesNotKnow_StayAndAreShown()
    {
        var config = Config();
        var profile = new ProfileModel { Name = "x" };
        Profiles.Capture(profile, config);
        var added = new BoxModel { Id = "aaaa0003", Name = "New", Bounds = new PixelRect(5, 5, 100, 100), IsHidden = true };
        config.Boxes.Add(added);

        Profiles.Apply(config, profile);

        Assert.False(added.IsHidden);
        Assert.Equal(new PixelRect(5, 5, 100, 100), added.Bounds);
        Assert.Equal(3, config.Boxes.Count); // nothing is ever removed
    }

    [Fact]
    public void Clone_IsDeep_AndValidatorRepairsProfiles()
    {
        var config = Config();
        var profile = new ProfileModel { Name = "  " };
        Profiles.Capture(profile, config);
        var copy = profile.Clone();
        copy.Boxes["aaaa0001"].IsHidden = true;
        Assert.False(profile.Boxes["aaaa0001"].IsHidden);

        config.Settings.Profiles = [profile, null!, new ProfileModel { Id = profile.Id, Name = new string('n', 99) }];
        config.Settings.ActiveProfileId = "ffffffff";
        ConfigValidator.Normalize(config);

        Assert.Equal(2, config.Settings.Profiles.Count);
        Assert.Equal("Profile", config.Settings.Profiles[0].Name);
        Assert.Equal(ProfileModel.MaxNameLength, config.Settings.Profiles[1].Name.Length);
        Assert.NotEqual(config.Settings.Profiles[0].Id, config.Settings.Profiles[1].Id);
        Assert.Equal(config.Settings.Profiles[0].Id, config.Settings.ActiveProfileId);
    }
}

public sealed class SuggestionLogTests
{
    [Fact]
    public void OfferedOnce_PerPathAndCreationTime()
    {
        var log = new SuggestionLog();
        var created = new DateTime(2026, 10, 18, 9, 0, 0, DateTimeKind.Utc);
        string key = SuggestionLog.Key(@"C:\Users\x\Desktop\a.pdf", created);

        Assert.False(log.WasOffered(key));
        log.Add(key);
        log.Add(key);
        Assert.True(log.WasOffered(key));
        Assert.True(log.WasOffered(SuggestionLog.Key(@"c:\users\X\desktop\A.PDF", created)));
        Assert.False(log.WasOffered(SuggestionLog.Key(@"C:\Users\x\Desktop\a.pdf", created.AddMinutes(5)))); // a new file with the same name
        Assert.Single(log.Offered);
    }

    [Fact]
    public void KeepsOnlyTheMostRecent()
    {
        var log = new SuggestionLog();
        for (int i = 0; i < SuggestionLog.MaxEntries + 10; i++)
        {
            log.Add("k" + i);
        }

        Assert.Equal(SuggestionLog.MaxEntries, log.Offered.Count);
        Assert.False(log.WasOffered("k0"));
        Assert.True(log.WasOffered("k" + (SuggestionLog.MaxEntries + 9)));
    }
}

public sealed class SpaceShortcutTests
{
    [Theory]
    [InlineData(true, true, false, HotkeyConflict.None)]       // Ctrl+Alt+Space: the launcher default
    [InlineData(false, true, false, HotkeyConflict.Windows)]   // Alt+Space: every window's system menu
    [InlineData(true, false, false, HotkeyConflict.CommonApplication)] // Ctrl+Space: input methods, code completion
    [InlineData(false, false, true, HotkeyConflict.CommonApplication)] // Shift+Space
    public void Space(bool control, bool alt, bool shift, HotkeyConflict expected)
    {
        var hotkey = new HotkeySetting { Control = control, Alt = alt, Shift = shift, Key = "Space" };

        Assert.True(hotkey.IsValid());
        Assert.Equal(expected, HotkeyConflicts.Check(hotkey));
    }

    [Fact]
    public void NewActions_HaveTheirDefaults()
    {
        var settings = new GlobalSettings();

        Assert.Equal("Ctrl+Alt+Space", ShortcutActions.Get(settings, ShortcutActions.Launcher).ToString());
        Assert.Equal(string.Empty, ShortcutActions.Get(settings, ShortcutActions.Focus).Key); // off until chosen
        Assert.Equal(string.Empty, ShortcutActions.Get(settings, ShortcutActions.Screenshot).Key);
        Assert.Equal(string.Empty, ShortcutActions.Get(settings, ShortcutActions.ScreenRecord).Key);
        Assert.Equal("Ctrl+Alt+C", ShortcutActions.Get(settings, ShortcutActions.Converter).ToString());
        Assert.Equal(7, ShortcutActions.All.Count); // + screenshot and screen recording (Phase 5), converter
    }
}
