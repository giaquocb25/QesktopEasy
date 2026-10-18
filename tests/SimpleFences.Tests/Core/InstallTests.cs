using SimpleFences.App.Infrastructure;
using SimpleFences.App.Services;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Install;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.Tests.Core;

public sealed class InstallLayoutTests
{
    private static readonly InstallLayout User = InstallLayout.ForUser(@"C:\Users\An\AppData\Local", @"C:\Users\An\AppData\Roaming\Microsoft\Windows\Start Menu\Programs");

    [Fact]
    public void PerUserLayout_NeedsNoAdministratorRights()
    {
        Assert.Equal(@"C:\Users\An\AppData\Local\Programs\Qesktop Easy", User.InstallDirectory);
        Assert.Equal(@"C:\Users\An\AppData\Local\Programs\Qesktop Easy\QesktopEasy.exe", User.ExePath);
        Assert.EndsWith(@"Start Menu\Programs\Qesktop Easy.lnk", User.StartMenuShortcut);
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\QesktopEasy", User.UninstallKeyPath); // HKCU
    }

    [Fact]
    public void SandboxLayout_StaysInsideTheSandbox()
    {
        var layout = InstallLayout.ForSandbox(@"D:\t\box");

        Assert.StartsWith(@"D:\t\box\", layout.InstallDirectory);
        Assert.StartsWith(@"D:\t\box\", layout.StartMenuShortcut);
        Assert.DoesNotContain(@"CurrentVersion\Uninstall", layout.UninstallKeyPath);
    }

    [Fact]
    public void AppsEntry_UninstallsWithTheInstalledExe()
    {
        var values = User.UninstallValues("0.9.0", 150_000, new DateTime(2026, 10, 18)).ToDictionary(v => v.Key, v => v.Value);

        Assert.Equal("Qesktop Easy", values["DisplayName"]);
        Assert.Equal("0.9.0", values["DisplayVersion"]);
        Assert.Equal("\"" + User.ExePath + "\" --uninstall", values["UninstallString"]);
        Assert.Equal("\"" + User.ExePath + "\" --uninstall --quiet", values["QuietUninstallString"]);
        Assert.Equal(150_000, values["EstimatedSize"]);
        Assert.Equal("20261018", values["InstallDate"]);
        Assert.Equal(1, values["NoModify"]);
    }

    [Fact]
    public void OnlyTheOwnProgramFolder_MayBeDeleted()
    {
        Func<string, bool> exists = p => p.EndsWith("QesktopEasy.exe", StringComparison.OrdinalIgnoreCase);

        Assert.True(User.IsOwnProgramFolder(User.InstallDirectory, exists));
        Assert.True(User.IsOwnProgramFolder(User.InstallDirectory + @"\", exists));
        Assert.False(User.IsOwnProgramFolder(@"C:\Users\An\AppData\Local\Programs", exists));
        Assert.False(User.IsOwnProgramFolder(@"C:\Users\An\Desktop", exists));
        Assert.False(User.IsOwnProgramFolder(@"C:\", exists));
        Assert.False(User.IsOwnProgramFolder(User.InstallDirectory, _ => false)); // the app is not there

        var odd = new InstallLayout(@"C:\Users\An\Documents", @"C:\x.lnk", "k");
        Assert.False(odd.IsOwnProgramFolder(@"C:\Users\An\Documents", exists)); // a user folder, even if configured
    }

    [Fact]
    public void FilesToCopy_StayInsideTheSourceFolder_AndSkipSymbols()
    {
        string source = @"C:\Downloads\QesktopEasy-0.9.0";
        var files = InstallLayout.FilesToCopy(source,
        [
            source + @"\QesktopEasy.exe",
            source + @"\QesktopEasy.pdb",
            source + @"\Assets\app.ico",
            source + @"\..\other.txt",
            @"D:\elsewhere.dll",
        ]);

        Assert.Equal([@"Assets\app.ico", "QesktopEasy.exe"], files);
    }

    [Fact]
    public void InstalledCopy_IsRecognised()
    {
        Assert.True(User.IsInstalledCopy(User.ExePath));
        Assert.False(User.IsInstalledCopy(@"C:\Downloads\QesktopEasy-0.9.0\QesktopEasy.exe"));
        Assert.False(User.IsInstalledCopy(null));
    }

    [Fact]
    public void SetupCommands_AreParsedWithTheirFlags()
    {
        var install = CommandLineOptions.Parse(["--install", "--quiet", "--no-launch"]);
        Assert.Equal(StartupCommand.Install, install.Command);
        Assert.True(install.Quiet);
        Assert.True(install.NoLaunch);

        var uninstall = CommandLineOptions.Parse(["--uninstall"]);
        Assert.Equal(StartupCommand.Uninstall, uninstall.Command);
        Assert.False(uninstall.Quiet);
    }
}

/// <summary>Uninstalling puts the Desktop back: box items return, hidden icons are shown, nothing is deleted or overwritten.</summary>
public sealed class UninstallRestoreTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void BoxItemsGoBack_HiddenIconsReappear_AndEmptyFoldersGo()
    {
        var env = AppEnvironment.ForSandbox(_temp.Path);
        var config = new AppConfig();
        config.Settings.StorageFolderName = "Qesktop Easy";
        var box = BoxModel.Create("Tài liệu", new(0, 0, 300, 200));
        config.Boxes.Add(box);
        var storage = new BoxStorage(env.DesktopPath, config.Settings.StorageFolderName);
        storage.EnsureRoot("readme");
        string folder = storage.EnsureBoxFolder(box);
        File.WriteAllText(Path.Combine(folder, "Báo cáo.docx"), "moved into the box");
        File.WriteAllText(Path.Combine(folder, "a.txt"), "from the box");
        File.WriteAllText(Path.Combine(env.DesktopPath, "a.txt"), "already on the Desktop");

        // An icon hidden on the Desktop with a shortcut in the box (the "hide instead of move" mode).
        string original = Path.Combine(env.DesktopPath, "Hợp đồng.pdf");
        File.WriteAllText(original, "hidden original");
        var hider = new FileTransferService(storage, new FakeShortcutWriter(), new MemoryJournal(), _ => { });
        var hide = hider.Execute(hider.PlanAdd([original], folder, DesktopDropAction.Move, hideOnDesktop: true));
        var outcome = Assert.Single(hide.Outcomes);
        config.HiddenItems.Add(new HiddenDesktopItem { ReferencePath = outcome.FinalPath!, OriginalPath = original });
        Assert.True(File.GetAttributes(original).HasFlag(FileAttributes.Hidden));
        new ConfigStore(env.Paths).Save(config);

        var report = Setup.RestoreDesktop(env, moveItemsBack: true);

        Assert.Equal(0, report.Failed);
        Assert.Equal(3, report.Restored);
        Assert.Equal("moved into the box", File.ReadAllText(Path.Combine(env.DesktopPath, "Báo cáo.docx")));
        Assert.Equal("already on the Desktop", File.ReadAllText(Path.Combine(env.DesktopPath, "a.txt"))); // not overwritten
        Assert.Equal("from the box", File.ReadAllText(Path.Combine(env.DesktopPath, "a (2).txt")));
        Assert.False(File.GetAttributes(original).HasFlag(FileAttributes.Hidden));
        Assert.Equal("hidden original", File.ReadAllText(original));
        Assert.False(Directory.Exists(storage.RootPath)); // only the marker and read-me were left
        Assert.Empty(new ConfigStore(env.Paths).Load().Config.HiddenItems);
    }

    [Fact]
    public void UserFilesInTheStorageRoot_KeepTheFolder()
    {
        var env = AppEnvironment.ForSandbox(_temp.Path);
        var config = new AppConfig();
        config.Settings.StorageFolderName = "Qesktop Easy";
        var storage = new BoxStorage(env.DesktopPath, config.Settings.StorageFolderName);
        storage.EnsureRoot("readme");
        File.WriteAllText(Path.Combine(storage.RootPath, "ghi chú của tôi.txt"), "mine");
        new ConfigStore(env.Paths).Save(config);

        Setup.RestoreDesktop(env, moveItemsBack: true);

        Assert.Equal("mine", File.ReadAllText(Path.Combine(storage.RootPath, "ghi chú của tôi.txt")));
    }

    [Fact]
    public void KeepingItemsInTheBoxes_StillShowsHiddenIcons()
    {
        var env = AppEnvironment.ForSandbox(_temp.Path);
        var config = new AppConfig();
        var box = BoxModel.Create("A", new(0, 0, 300, 200));
        config.Boxes.Add(box);
        var storage = new BoxStorage(env.DesktopPath, config.Settings.StorageFolderName);
        storage.EnsureRoot("readme");
        string folder = storage.EnsureBoxFolder(box);
        File.WriteAllText(Path.Combine(folder, "stays.txt"), "x");
        string original = Path.Combine(env.DesktopPath, "photo.png");
        File.WriteAllText(original, "png");
        var hider = new FileTransferService(storage, new FakeShortcutWriter(), new MemoryJournal(), _ => { });
        var outcome = Assert.Single(hider.Execute(hider.PlanAdd([original], folder, DesktopDropAction.Move, hideOnDesktop: true)).Outcomes);
        config.HiddenItems.Add(new HiddenDesktopItem { ReferencePath = outcome.FinalPath!, OriginalPath = original });
        new ConfigStore(env.Paths).Save(config);

        var report = Setup.RestoreDesktop(env, moveItemsBack: false);

        Assert.Equal(0, report.Failed);
        Assert.False(File.GetAttributes(original).HasFlag(FileAttributes.Hidden));
        Assert.True(File.Exists(Path.Combine(folder, "stays.txt")));
    }
}
