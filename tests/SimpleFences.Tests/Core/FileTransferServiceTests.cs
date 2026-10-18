using SimpleFences.Core.FileOps;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.Core;

public sealed class FileTransferServiceTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly string _desktop;
    private readonly BoxStorage _storage;
    private readonly FakeShortcutWriter _shortcuts = new();
    private readonly MemoryJournal _journal = new();
    private readonly FileTransferService _service;
    private readonly BoxModel _boxA;
    private readonly BoxModel _boxB;
    private readonly string _folderA;
    private readonly string _folderB;

    public FileTransferServiceTests()
    {
        _desktop = _temp.Dir("Desktop");
        _storage = new BoxStorage(_desktop, "SimpleFences");
        _storage.EnsureRoot("readme");
        _boxA = BoxModel.Create("A", new(0, 0, 300, 200));
        _boxB = BoxModel.Create("B", new(400, 0, 300, 200));
        _folderA = _storage.EnsureBoxFolder(_boxA);
        _folderB = _storage.EnsureBoxFolder(_boxB);
        _service = new FileTransferService(_storage, _shortcuts, _journal);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void DesktopFile_IsMovedIntoBox_AndJournaled()
    {
        string source = _temp.File("Desktop/report.txt", "content");

        var plan = _service.PlanAdd([source], _folderA, DesktopDropAction.Move);
        var result = _service.Execute(plan);

        Assert.Equal(TransferKind.Move, Assert.Single(plan.Operations).Kind);
        Assert.Equal(1, result.Succeeded);
        Assert.False(File.Exists(source));
        Assert.Equal("content", File.ReadAllText(Path.Combine(_folderA, "report.txt")));
        var record = Assert.Single(_journal.Records);
        Assert.Equal(source, record.Source);
    }

    [Fact]
    public void DesktopFolder_IsMovedWithItsContent()
    {
        string folder = _temp.Dir("Desktop/Project");
        _temp.File("Desktop/Project/inner/a.txt", "a");

        var result = _service.Execute(_service.PlanAdd([folder], _folderA, DesktopDropAction.Move));

        Assert.Equal(1, result.Succeeded);
        Assert.False(Directory.Exists(folder));
        Assert.Equal("a", File.ReadAllText(Path.Combine(_folderA, "Project", "inner", "a.txt")));
    }

    [Fact]
    public void NameCollision_KeepsBothFiles()
    {
        File.WriteAllText(Path.Combine(_folderA, "a.txt"), "already in box");
        string source = _temp.File("Desktop/a.txt", "from desktop");

        var plan = _service.PlanAdd([source], _folderA, DesktopDropAction.Move);
        _service.Execute(plan);

        var op = Assert.Single(plan.Operations);
        Assert.True(op.Renamed);
        Assert.Equal("a (2).txt", op.TargetName);
        Assert.Equal("already in box", File.ReadAllText(Path.Combine(_folderA, "a.txt")));
        Assert.Equal("from desktop", File.ReadAllText(Path.Combine(_folderA, "a (2).txt")));
    }

    [Fact]
    public void TargetCreatedAfterPlanning_IsNeverOverwritten()
    {
        string source = _temp.File("Desktop/race.txt", "mine");
        var plan = _service.PlanAdd([source], _folderA, DesktopDropAction.Move);

        // Something else creates the planned name before execution.
        File.WriteAllText(plan.Operations[0].TargetPath, "someone else");
        var result = _service.Execute(plan);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal("someone else", File.ReadAllText(Path.Combine(_folderA, "race.txt")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_folderA, "race (2).txt")));
    }

    [Fact]
    public void ExternalFile_GetsShortcut_AndSourceIsUntouched()
    {
        string source = _temp.File("Elsewhere/data.xlsx", "keep me");

        var plan = _service.PlanAdd([source], _folderA, DesktopDropAction.Move);
        var result = _service.Execute(plan);

        var op = Assert.Single(plan.Operations);
        Assert.Equal(TransferKind.CreateShortcut, op.Kind);
        Assert.Equal("data.xlsx.lnk", op.TargetName);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal("keep me", File.ReadAllText(source));
        Assert.True(File.Exists(Path.Combine(_folderA, "data.xlsx.lnk")));
        Assert.Empty(Directory.EnumerateFiles(_folderA, ".sf-tmp-*"));
    }

    [Fact]
    public void ExternalShortcutFile_IsCopied_NotMoved()
    {
        string source = _temp.File("Public/Chrome.lnk", "lnk bytes");

        var plan = _service.PlanAdd([source], _folderA, DesktopDropAction.Move);
        _service.Execute(plan);

        Assert.Equal(TransferKind.CopyFile, plan.Operations[0].Kind);
        Assert.True(File.Exists(source));
        Assert.Equal("lnk bytes", File.ReadAllText(Path.Combine(_folderA, "Chrome.lnk")));
    }

    [Fact]
    public void DesktopFile_WithShortcutPolicy_StaysOnDesktop()
    {
        string source = _temp.File("Desktop/keep.docx");

        var plan = _service.PlanAdd([source], _folderA, DesktopDropAction.Shortcut);
        _service.Execute(plan);

        Assert.Equal(TransferKind.CreateShortcut, plan.Operations[0].Kind);
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void ItemFromAnotherBox_IsMoved()
    {
        string source = Path.Combine(_folderB, "note.txt");
        File.WriteAllText(source, "n");

        var result = _service.Execute(_service.PlanAdd([source], _folderA, DesktopDropAction.Shortcut));

        Assert.Equal(1, result.Succeeded);
        Assert.False(File.Exists(source));
        Assert.True(File.Exists(Path.Combine(_folderA, "note.txt")));
    }

    [Fact]
    public void SkipReasons_AreReported()
    {
        string inTarget = Path.Combine(_folderA, "same.txt");
        File.WriteAllText(inTarget, "s");
        string missing = _temp.Combine("Desktop", "gone.txt");

        var plan = _service.PlanAdd([inTarget, missing, _storage.RootPath, _folderA], _folderA, DesktopDropAction.Move);

        Assert.All(plan.Operations, o => Assert.Equal(TransferKind.Skip, o.Kind));
        Assert.Equal(TransferSkipReason.AlreadyInTarget, plan.Operations[0].SkipReason);
        Assert.Equal(TransferSkipReason.SourceMissing, plan.Operations[1].SkipReason);
        Assert.Equal(TransferSkipReason.IsStorageRoot, plan.Operations[2].SkipReason);
        Assert.Equal(TransferSkipReason.IsStorageRoot, plan.Operations[3].SkipReason);
        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void LockedFile_FailsWithoutStoppingTheBatch()
    {
        string locked = _temp.File("Desktop/locked.txt", "busy");
        string free = _temp.File("Desktop/free.txt", "ok");
        var plan = _service.PlanAdd([locked, free], _folderA, DesktopDropAction.Move);

        TransferResult result;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = _service.Execute(plan);
        }

        var lockedOutcome = result.Outcomes.Single(o => o.Operation.Source == locked);
        Assert.Equal(TransferStatus.Failed, lockedOutcome.Status);
        Assert.Equal(TransferError.Locked, lockedOutcome.Error);
        Assert.True(File.Exists(locked));
        Assert.Equal(1, result.Succeeded);
        Assert.True(File.Exists(Path.Combine(_folderA, "free.txt")));
    }

    [Fact]
    public void SourceDeletedAfterPlanning_FailsAsNotFound()
    {
        string source = _temp.File("Desktop/vanish.txt");
        var plan = _service.PlanAdd([source], _folderA, DesktopDropAction.Move);
        File.Delete(source);

        var result = _service.Execute(plan);

        Assert.Equal(TransferError.NotFound, Assert.Single(result.Outcomes).Error);
    }

    [Fact]
    public void RestoreToDesktop_MovesEverything_WithUniqueNames()
    {
        File.WriteAllText(Path.Combine(_folderA, "x.txt"), "A");
        File.WriteAllText(Path.Combine(_folderB, "x.txt"), "B");
        _temp.File("Desktop/x.txt", "desktop");
        string hidden = Path.Combine(_folderA, "hidden.txt");
        File.WriteAllText(hidden, "h");
        File.SetAttributes(hidden, FileAttributes.Hidden);

        var plan = _service.PlanRestoreToDesktop([_folderA, _folderB]);
        var result = _service.Execute(plan);

        Assert.Equal(3, result.Succeeded);
        Assert.Equal("desktop", File.ReadAllText(Path.Combine(_desktop, "x.txt")));
        var restored = new[] { "x (2).txt", "x (3).txt" }.Select(n => File.ReadAllText(Path.Combine(_desktop, n))).Order().ToArray();
        Assert.Equal(["A", "B"], restored);
        Assert.True(File.Exists(Path.Combine(_desktop, "hidden.txt")));
        Assert.True(_storage.TryRemoveEmptyFolder(_boxA));
        Assert.False(Directory.Exists(_folderA));
    }

    [Fact]
    public void TryRemoveEmptyFolder_RefusesWhenContentRemains()
    {
        File.WriteAllText(Path.Combine(_folderA, "keep.txt"), "k");

        Assert.False(_storage.TryRemoveEmptyFolder(_boxA));
        Assert.True(File.Exists(Path.Combine(_folderA, "keep.txt")));
    }
}

public sealed class BoxStorageTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void EnsureRoot_CreatesHiddenRootWithMarkerAndReadme()
    {
        string desktop = _temp.Dir("Desktop");
        var storage = new BoxStorage(desktop, "SimpleFences");

        storage.EnsureRoot("hello");

        var root = new DirectoryInfo(storage.RootPath);
        Assert.True(root.Attributes.HasFlag(FileAttributes.Hidden));
        Assert.True(File.Exists(Path.Combine(storage.RootPath, BoxStorage.MarkerFileName)));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(storage.RootPath, BoxStorage.ReadmeFileName)));
    }

    [Fact]
    public void ChooseStorageFolderName_NeverAdoptsTheUsersOwnFolder()
    {
        string desktop = _temp.Dir("Desktop");
        _temp.File("Desktop/Qesktop Easy/user-file.txt");

        Assert.Equal("Qesktop Easy (2)", BoxStorage.ChooseStorageFolderName(desktop));
    }

    [Fact]
    public void ChooseStorageFolderName_ReusesOurOwnRoot()
    {
        string desktop = _temp.Dir("Desktop");
        new BoxStorage(desktop, "Qesktop Easy").EnsureRoot("r");

        Assert.Equal("Qesktop Easy", BoxStorage.ChooseStorageFolderName(desktop));
    }

    [Fact]
    public void FindOrphanFolders_ReportsOnlyUnknownFoldersWithContent()
    {
        string desktop = _temp.Dir("Desktop");
        var storage = new BoxStorage(desktop, "SimpleFences");
        storage.EnsureRoot("r");
        var known = BoxModel.Create("Known", new(0, 0, 200, 200));
        storage.EnsureBoxFolder(known);
        _temp.Dir("Desktop/SimpleFences/Box_empty000");
        _temp.File("Desktop/SimpleFences/Box_lost0000/doc.txt");

        var orphans = storage.FindOrphanFolders([known]);

        Assert.Equal("Box_lost0000", Path.GetFileName(Assert.Single(orphans)));
    }
}

public sealed class NameCollisionTests
{
    [Theory]
    [InlineData("a.txt", false, "a (2).txt")]
    [InlineData("archive.tar.gz", false, "archive.tar (2).gz")]
    [InlineData("v1.2", true, "v1.2 (2)")]
    [InlineData("README", false, "README (2)")]
    public void FirstFreeName_FollowsExplorerPattern(string name, bool isDirectory, string expected)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine("C:\\d", name) };

        string result = NameCollision.GetAvailablePath("C:\\d", name, isDirectory, taken.Contains);

        Assert.Equal(Path.Combine("C:\\d", expected), result);
    }

    [Fact]
    public void SkipsEveryTakenNumber()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "C:\\d\\a.txt", "C:\\d\\a (2).txt", "C:\\d\\A (3).TXT" };

        Assert.Equal("C:\\d\\a (4).txt", NameCollision.GetAvailablePath("C:\\d", "a.txt", false, taken.Contains));
    }
}
