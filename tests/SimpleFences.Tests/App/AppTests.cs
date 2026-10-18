using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.Tests.App;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData(new string[0], StartupCommand.None)]
    [InlineData(new[] { "--autostart" }, StartupCommand.Autostart)]
    [InlineData(new[] { "--settings" }, StartupCommand.Settings)]
    [InlineData(new[] { "--TOGGLE" }, StartupCommand.Toggle)]
    [InlineData(new[] { "--draw" }, StartupCommand.Draw)]
    [InlineData(new[] { "--exit" }, StartupCommand.Exit)]
    [InlineData(new[] { "--unknown" }, StartupCommand.None)]
    public void Parse(string[] args, StartupCommand expected)
    {
        Assert.Equal(expected, CommandLineOptions.Parse(args).Command);
    }

    [Fact]
    public void NewBox_CarriesTheCursorPositionThroughThePipe()
    {
        var options = CommandLineOptions.Parse(["--new-box"], new PixelPoint(-1920, 345));

        var received = CommandLineOptions.FromPipeMessage(options.ToPipeMessage());

        Assert.Equal(StartupCommand.NewBox, received.Command);
        Assert.Equal(new PixelPoint(-1920, 345), received.Point);
    }

    [Theory]
    [InlineData(StartupCommand.Settings)]
    [InlineData(StartupCommand.Toggle)]
    [InlineData(StartupCommand.Draw)]
    [InlineData(StartupCommand.Exit)]
    public void PipeRoundTrip(StartupCommand command)
    {
        Assert.Equal(command, CommandLineOptions.FromPipeMessage(new CommandLineOptions(command).ToPipeMessage()).Command);
    }

    [Fact]
    public void PlainSecondLaunch_MeansShowSettings()
    {
        Assert.Equal("show", new CommandLineOptions(StartupCommand.None).ToPipeMessage());
        Assert.Equal(StartupCommand.None, CommandLineOptions.FromPipeMessage("garbage text").Command);
    }

    [Fact]
    public void RenderUi_TakesTheOutputFolder()
    {
        var options = CommandLineOptions.Parse(["--render-ui", @"C:\out"]);

        Assert.Equal(StartupCommand.RenderUi, options.Command);
        Assert.Equal(@"C:\out", options.Directory);
    }
}

public sealed class BoxViewModelTests
{
    private static readonly DateTime Stamp = new(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);

    private static BoxItem Item(string name, bool dir = false) => new($@"C:\box\{name}", name, dir, Stamp, 0);

    [Fact]
    public void SyncItems_ReloadsIconWhenFileChangedOnDisk() => Sta.Run(() =>
    {
        var vm = new BoxViewModel(new BoxModel());
        vm.SyncItems([Item("a")]);

        var changed = vm.SyncItems([Item("a") with { LastWriteTimeUtc = Stamp.AddMinutes(5) }]);

        Assert.Single(changed);
    });

    [Fact]
    public void SyncItems_KeepsExistingTilesAndFollowsNewOrder() => Sta.Run(() =>
    {
        var vm = new BoxViewModel(new BoxModel { Name = "t" });
        var first = vm.SyncItems([Item("a"), Item("b"), Item("c")]);
        var b = vm.Items[1];
        b.IsSelected = true;

        var second = vm.SyncItems([Item("c"), Item("b"), Item("d")]);

        Assert.Equal(3, first.Count);
        Assert.Equal(["c", "b", "d"], vm.Items.Select(i => i.Item.FileName));
        Assert.Same(b, vm.Items[1]);
        Assert.True(vm.Items[1].IsSelected);
        Assert.Equal("d", Assert.Single(second).Item.FileName);
        Assert.False(vm.IsEmpty);
    });

    [Fact]
    public void SyncItems_EmptyFolderShowsHint() => Sta.Run(() =>
    {
        var vm = new BoxViewModel(new BoxModel());
        vm.SyncItems([Item("a")]);

        vm.SyncItems([]);

        Assert.Empty(vm.Items);
        Assert.True(vm.IsEmpty);
    });

    [Fact]
    public void CollapsedBox_AlwaysShowsItsTitle() => Sta.Run(() =>
    {
        var style = BoxStyle.CreateDefault(ThemeKind.Dark);
        style.ShowTitle = false;
        var vm = new BoxViewModel(new BoxModel());
        vm.ApplyStyle(style, System.Windows.Media.Colors.DodgerBlue, true);

        Assert.False(vm.ShowTitleRow);
        vm.IsCollapsed = true;
        Assert.True(vm.ShowTitleRow);
        Assert.False(vm.ShowContent);
        vm.IsHoverExpanded = true;
        Assert.True(vm.ShowContent);
    });

    [Fact]
    public void FullyTransparentBackground_StaysClickable() => Sta.Run(() =>
    {
        var style = BoxStyle.CreateDefault(ThemeKind.Dark);
        style.BackgroundOpacity = 0;
        var vm = new BoxViewModel(new BoxModel());

        vm.ApplyStyle(style, System.Windows.Media.Colors.DodgerBlue, true);

        var brush = Assert.IsType<System.Windows.Media.SolidColorBrush>(vm.Background);
        Assert.Equal(1, brush.Color.A); // alpha 0 would let clicks and drops fall through to the desktop
    });
}

public sealed class StyleViewModelTests
{
    [Fact]
    public void Transparency_IsTheInverseOfOpacity()
    {
        var style = BoxStyle.CreateDefault(ThemeKind.Dark);
        var vm = new StyleViewModel(style);
        int changes = 0;
        vm.Changed += (_, _) => changes++;

        vm.Transparency = 70;

        Assert.Equal(0.3, style.BackgroundOpacity, 3);
        Assert.Equal(70, vm.Transparency);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void InvalidColor_IsRejected()
    {
        var style = BoxStyle.CreateDefault(ThemeKind.Dark);
        var vm = new StyleViewModel(style);

        vm.BackgroundColor = "blue";
        vm.BorderColor = "#00ff00";

        Assert.Equal("#1E1F24", style.BackgroundColor);
        Assert.Equal("#00FF00", style.BorderColor);
    }

    [Fact]
    public void IconSize_SnapsToSteps()
    {
        var style = BoxStyle.CreateDefault(ThemeKind.Dark);
        var vm = new StyleViewModel(style) { IconSize = 61 };

        Assert.Equal(64, style.IconSize);
        vm.IconSize = 500;
        Assert.Equal(BoxStyle.MaxIconSize, style.IconSize);
    }
}

public sealed class CoreAdditionsTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void PlanMoveTo_MovesSelectedItemsWithFreeNames()
    {
        string desktop = _temp.Dir("Desktop");
        var storage = new BoxStorage(desktop, "SimpleFences");
        storage.EnsureRoot("r");
        string folder = storage.EnsureBoxFolder(BoxModel.Create("A", new(0, 0, 300, 200)));
        string a = Path.Combine(folder, "a.txt");
        File.WriteAllText(a, "box");
        _temp.File("Desktop/a.txt", "desktop");
        var service = new FileTransferService(storage, new FakeShortcutWriter());

        var plan = service.PlanMoveTo([a, Path.Combine(folder, "missing.txt")], desktop);
        var result = service.Execute(plan);

        Assert.Equal(TransferSkipReason.SourceMissing, plan.Operations[1].SkipReason);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal("desktop", File.ReadAllText(Path.Combine(desktop, "a.txt")));
        Assert.Equal("box", File.ReadAllText(Path.Combine(desktop, "a (2).txt")));
    }

    [Fact]
    public void CopyFrom_CopiesEveryValueButKeepsIdentity()
    {
        var target = BoxStyle.CreateDefault(ThemeKind.Dark);
        var source = BoxStyle.CreateDefault(ThemeKind.Light);
        source.IconSize = 80;
        source.TitleMode = TitleVisibility.OnHover;

        target.CopyFrom(source);

        Assert.True(target.SameAs(source));
        Assert.NotSame(source, target);
        Assert.Equal(ThemeKind.Light, target.ColorTheme());
        Assert.Equal(ThemeKind.Dark, BoxStyle.CreateDefault(ThemeKind.Dark).ColorTheme());
    }
}

/// <summary>Command-line options added after the first release.</summary>
public sealed class CommandLineExtraTests
{
    [Fact]
    public void RenderCommand_TakesAnOptionalLanguage()
    {
        var options = CommandLineOptions.Parse(["--render-ui", @"C:\out", "en"]);
        Assert.Equal(StartupCommand.RenderUi, options.Command);
        Assert.Equal("en", options.Second);
        Assert.Null(CommandLineOptions.Parse(["--render-ui", @"C:\out"]).Second);
    }
}

/// <summary>Every string the UI asks for must exist in Strings.resx (the neutral, Vietnamese resources).</summary>
public sealed class LocalizationTests
{
    private static readonly string AppSource = Path.Combine(FindRepositoryRoot(), "src", "SimpleFences.App");

    [Fact]
    public void AllReferencedKeysExist()
    {
        var keys = ResourceKeys();
        var missing = ReferencedKeys().Where(k => !keys.Contains(k)).OrderBy(k => k).ToList();

        Assert.True(missing.Count == 0, "Missing resource keys: " + string.Join(", ", missing));
    }

    [Fact]
    public void DynamicKeysExistForEveryEnumValue()
    {
        var keys = ResourceKeys();
        var expected = Enum.GetNames<TransferError>().Select(n => "TransferError_" + n)
            .Concat(Enum.GetNames<TransferKind>().Select(n => "TransferKind_" + n))
            .Concat(Enum.GetNames<SnapshotKind>().Select(n => "SnapshotKind_" + n))
            .Concat(new[] { 32, 48, 64, 80 }.Select(s => "IconSize_" + s))
            .Concat(ShortcutActions.All.SelectMany(a => new[] { "Shortcut_" + ShortcutRowViewModel.Key(a), "Shortcut_" + ShortcutRowViewModel.Key(a) + "Desc" }))
            .Concat(Enum.GetValues<HotkeyConflict>().Where(c => c is not (HotkeyConflict.None or HotkeyConflict.Duplicate)).Select(c => "Hotkey_Warn_" + c))
            .Concat(Enum.GetNames<SimpleFences.Core.Graphics.GraphicsPreset>().SelectMany(p => new[] { "Graphics_" + p, "Graphics_" + p + "Desc" }))
            .Concat(Enum.GetNames<SimpleFences.Core.Graphics.BoxSurface>().Select(s => "Graphics_Surface_" + s))
            .Concat(Enum.GetNames<SimpleFences.Core.Automation.ItemCategory>().SelectMany(c => new[] { "Category_" + c, "CategoryBox_" + c }))
            .Concat(Enum.GetNames<SimpleFences.Core.Automation.ProfileKind>().Select(k => "Profile_" + k))
            .Concat(Enum.GetNames<SimpleFences.Core.Weather.WeatherCondition>().Select(c => "Weather_" + c))
            .Concat(Enum.GetNames<SimpleFences.Core.Widgets.WidgetKind>().Select(k => "Widget_" + k))
            .Concat(Enum.GetNames<SimpleFences.Core.Widgets.ReminderRepeat>().SelectMany(r => new[] { "Repeat_" + r, "RepeatChoice_" + r }))
            .Concat(SimpleFences.Core.Widgets.NoteModel.Palette.Select(p => "NoteColor_" + p.Name));

        Assert.All(expected, key => Assert.Contains(key, keys));
    }

    [Fact]
    public void FormatStringsAreValid()
    {
        foreach (var key in ResourceKeys())
        {
            string value = Loc.T(key);
            var exception = Record.Exception(() => string.Format(Loc.Culture, value, "a", "b", "c", "d"));
            Assert.True(exception is null, $"{key}: {exception?.Message}");
        }
    }

    [Fact]
    public void ResourcesAreEmbeddedAndReadable()
    {
        Assert.Equal("Cài đặt Qesktop Easy", Loc.T("Settings_WindowTitle"));
        Assert.Equal("[No_Such_Key]", Loc.T("No_Such_Key"));
    }

    [Fact]
    public void EveryLanguageHasEveryKeyWithTheSamePlaceholders()
    {
        var neutral = ResourceValues("Strings.resx");
        foreach (var language in Loc.Languages.Skip(1))
        {
            var translated = ResourceValues($"Strings.{language.Code}.resx");
            Assert.Equal(neutral.Keys.Order(), translated.Keys.Order());
            foreach (var (key, value) in neutral)
            {
                Assert.True(Placeholders(value).SetEquals(Placeholders(translated[key])), $"{language.Code} {key}: placeholders differ");
                Assert.False(string.IsNullOrWhiteSpace(translated[key]), $"{language.Code} {key} is empty");
                var exception = Record.Exception(() => string.Format(CultureInfo.GetCultureInfo(language.Code), translated[key], "a", "b", "c", "d"));
                Assert.True(exception is null, $"{language.Code} {key}: {exception?.Message}");
            }
        }
    }

    [Fact]
    public void LanguagesMatchTheSettingsAndTheSatelliteAssemblyLoads()
    {
        Assert.Equal(GlobalSettings.SupportedLanguages, Loc.Languages.Select(l => l.Code));

        // Read through a separate ResourceManager: switching Loc itself would race with tests running in parallel.
        var resources = new ResourceManager("SimpleFences.App.Localization.Strings", typeof(Loc).Assembly);
        Assert.Equal("Settings", resources.GetString("Settings_Title", CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Cài đặt", resources.GetString("Settings_Title", CultureInfo.GetCultureInfo("vi")));
    }

    private static HashSet<string> Placeholders(string value) =>
        Regex.Matches(value, @"\{(\d+)[^}]*\}").Select(m => m.Groups[1].Value).ToHashSet();

    private static Dictionary<string, string> ResourceValues(string file)
    {
        var doc = XDocument.Load(Path.Combine(AppSource, "Localization", file));
        return doc.Root!.Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!, StringComparer.Ordinal);
    }

    private static HashSet<string> ResourceKeys()
    {
        var doc = XDocument.Load(Path.Combine(AppSource, "Localization", "Strings.resx"));
        return doc.Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> ReferencedKeys()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var call = new Regex(@"Loc\.[TF]\((?<args>[^;]*?)\)\s*[;,)\]}+]", RegexOptions.Singleline);
        var literal = new Regex("\"(?<key>[A-Z][A-Za-z]+_[A-Za-z0-9]+)\"");
        var xaml = new Regex(@"\{l:Tr (?<key>[A-Za-z0-9_]+)\}");
        foreach (var file in Directory.EnumerateFiles(AppSource, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            string text = File.ReadAllText(file);
            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Match m in call.Matches(text))
                {
                    foreach (Match k in literal.Matches(m.Groups["args"].Value))
                    {
                        string key = k.Groups["key"].Value;
                        if (!key.EndsWith('_'))
                        {
                            result.Add(key);
                        }
                    }
                }
            }
            else if (file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Match m in xaml.Matches(text))
                {
                    result.Add(m.Groups["key"].Value);
                }
            }
        }

        return result;
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SimpleFences.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
