using SimpleFences.Shell;

namespace SimpleFences.Tests.Shell;

/// <summary>Integration tests against the real Windows shell (run in the interactive user session).</summary>
public sealed class ShellIntegrationTests : IDisposable
{
    private static readonly string Notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "notepad.exe");
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Shortcut_CreateAndReadTarget()
    {
        string link = _temp.Combine("Notepad.lnk");

        Sta.Run(() => ShortcutFactory.Create(link, Notepad));
        string? target = Sta.Run(() => ShortcutFactory.ReadTarget(link));

        Assert.True(File.Exists(link));
        Assert.Equal(Notepad, target, ignoreCase: true);
    }

    [Fact]
    public void ShellShortcutWriter_WorksThroughCoreInterface()
    {
        string link = _temp.Combine("Folder.lnk");

        Sta.Run(() => new ShellShortcutWriter().CreateShortcut(link, _temp.Path));

        Assert.Equal(_temp.Path, Sta.Run(() => ShortcutFactory.ReadTarget(link)), ignoreCase: true);
    }

    [Fact]
    public async Task IconProvider_ReturnsRealIconAndDisplayName()
    {
        string text = _temp.File("Ghi chú.txt");
        using var provider = new ShellIconProvider();

        var exe = await provider.GetAsync(Notepad, 48, allowThumbnail: true);
        var txt = await provider.GetAsync(text, 32, allowThumbnail: false);
        var missing = await provider.GetAsync(_temp.Combine("missing.pdf"), 32, allowThumbnail: false);
        var overlay = await provider.GetLinkOverlayAsync();

        Assert.True(exe?.Icon?.HasVisiblePixels());
        Assert.Equal(48, exe!.Icon!.Width);
        Assert.Equal(32, txt!.Icon!.Width);
        Assert.False(string.IsNullOrEmpty(txt.DisplayName));
        Assert.True(missing?.Icon?.HasVisiblePixels()); // generic icon for the extension
        Assert.True(overlay?.Icon?.HasVisiblePixels());
    }

    [Fact]
    public async Task IconProvider_AfterDispose_ReturnsNull()
    {
        var provider = new ShellIconProvider();
        provider.Dispose();

        Assert.Null(await provider.GetAsync(Notepad, 32, false));
    }

    [Fact]
    public void ContextMenu_DescribesRealShellVerbs()
    {
        string file = _temp.File("menu.txt");

        var items = Sta.Run(() => ShellContextMenu.Describe([file]));

        Assert.Contains(items, i => string.Equals(i.Verb, "properties", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(items, i => string.Equals(i.Verb, "delete", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ContextMenu_RejectsItemsFromDifferentFolders()
    {
        string a = _temp.File("a/1.txt");
        string b = _temp.File("b/2.txt");

        Assert.Throws<ArgumentException>(() => Sta.Run(() => ShellContextMenu.Describe([a, b])));
    }

    [Fact]
    public void DesktopHost_IsFound()
    {
        IntPtr host = DesktopLayer.FindDesktopHost();

        Assert.NotEqual(IntPtr.Zero, host);
        Assert.NotEqual(IntPtr.Zero, DesktopLayer.FindDefView(host));
        Assert.True(DesktopLayer.IsDesktopWindow(host));
    }

    [Fact]
    public void Monitors_HaveWorkAreas()
    {
        var monitors = DisplayMonitors.GetAll();

        Assert.NotEmpty(monitors);
        Assert.Single(monitors, m => m.IsPrimary);
        Assert.All(monitors, m => Assert.True(m.WorkArea.Width > 0 && m.Dpi >= 96));
    }

    [Fact]
    public void TypeName_IsLocalizedByWindows()
    {
        Assert.False(string.IsNullOrWhiteSpace(SystemInfo.GetTypeName(".txt", false)));
        Assert.False(string.IsNullOrWhiteSpace(SystemInfo.GetTypeName(string.Empty, true)));
    }
}

public sealed class NativeHelpersTests
{
    [Fact]
    public void MenuNormalize_DropsRedundantSeparators()
    {
        var entries = new[]
        {
            MenuEntry.Separator,
            MenuEntry.Item(1, "a"),
            MenuEntry.Separator,
            MenuEntry.Separator,
            MenuEntry.Item(2, "b"),
            MenuEntry.Separator,
        };

        var normalized = NativeMenu.Normalize(entries);

        Assert.Equal([1, 0, 2], normalized.Select(e => e.Id));
        Assert.True(normalized[1].IsSeparator);
    }

    [Fact]
    public void NormalizeAlpha_NoAlphaChannel_BecomesOpaque()
    {
        byte[] pixels = [10, 20, 30, 0, 40, 50, 60, 0];

        GdiImaging.NormalizeAlpha(pixels, sourceHasAlpha: true);

        Assert.Equal(255, pixels[3]);
        Assert.Equal(255, pixels[7]);
    }

    [Fact]
    public void NormalizeAlpha_StraightAlpha_IsPremultiplied()
    {
        byte[] pixels = [200, 200, 200, 100];

        GdiImaging.NormalizeAlpha(pixels, sourceHasAlpha: true);

        Assert.Equal([78, 78, 78, 100], pixels);
    }

    [Fact]
    public void NormalizeAlpha_PremultipliedData_IsUntouched()
    {
        byte[] pixels = [50, 60, 70, 100, 0, 0, 0, 0];

        GdiImaging.NormalizeAlpha(pixels, sourceHasAlpha: true);

        Assert.Equal([50, 60, 70, 100, 0, 0, 0, 0], pixels);
    }
}

/// <summary>Start with Windows through a logon task instead of the (queued, delayed) Run key.</summary>
public sealed class StartupTaskTests
{
    [Fact]
    public void Xml_StartsAtThisUsersLogon_Unelevated_WithoutTimeLimit_AtNormalPriority()
    {
        var doc = System.Xml.Linq.XDocument.Parse(StartupTask.BuildXml(@"D:\Apps\Ngăn & Nắp\NganNap.exe", @"PC\Gia Quốc", "Ngăn Nắp <test>"));
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        string Value(string path) => doc.Descendants(ns + path).Single().Value;

        Assert.Equal(@"PC\Gia Quốc", doc.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        Assert.Equal("InteractiveToken", Value("LogonType"));
        Assert.Equal("LeastPrivilege", Value("RunLevel")); // elevated, Windows would block drag and drop from the desktop
        Assert.Equal("PT0S", Value("ExecutionTimeLimit")); // the default (3 days) would stop the app
        Assert.Equal("4", Value("Priority")); // the default (7) is below normal
        Assert.Equal("false", Value("DisallowStartIfOnBatteries"));
        Assert.Equal("IgnoreNew", Value("MultipleInstancesPolicy"));
        Assert.Equal("\"D:\\Apps\\Ngăn & Nắp\\NganNap.exe\"", Value("Command"));
        Assert.Equal("--autostart", Value("Arguments"));
        Assert.Empty(doc.Descendants(ns + "Delay"));
    }

    [Fact]
    public void RegistersAndRemovesARealTask_WithoutAdministratorRights()
    {
        string name = "QesktopEasy.Test." + Guid.NewGuid().ToString("N")[..8]; // never the real task
        string exe = Path.Combine(Path.GetTempPath(), "QesktopEasy Test", "QesktopEasy.exe");
        try
        {
            Assert.False(StartupTask.IsRegisteredFor(exe, name));
            StartupTask.Register(exe, "test", name);
            Assert.True(StartupTask.IsRegisteredFor(exe, name));
            Assert.False(StartupTask.IsRegisteredFor(@"C:\Other\QesktopEasy.exe", name));
        }
        finally
        {
            Assert.True(StartupTask.Delete(name));
        }

        Assert.False(StartupTask.Delete(name));
        Assert.False(StartupTask.IsRegisteredFor(exe, name));
    }
}
