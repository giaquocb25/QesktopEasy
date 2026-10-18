using SimpleFences.Core.FileOps;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.Tests.Core;

/// <summary>"Hide on Desktop" mode: files never move, only their Hidden attribute changes, and it is always undoable.</summary>
public sealed class HideOnDesktopTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly string _desktop;
    private readonly BoxStorage _storage;
    private readonly string _folder;
    private readonly MemoryJournal _journal = new();
    private readonly List<string> _notified = [];
    private readonly FileTransferService _service;

    public HideOnDesktopTests()
    {
        _desktop = _temp.Dir("Desktop");
        _storage = new BoxStorage(_desktop, "SimpleFences");
        _storage.EnsureRoot("readme");
        _folder = _storage.EnsureBoxFolder(BoxModel.Create("A", new(0, 0, 300, 200)));
        _service = new FileTransferService(_storage, new FakeShortcutWriter(), _journal, _notified.Add);
    }

    public void Dispose() => _temp.Dispose();

    private static bool IsHidden(string path) => File.GetAttributes(path).HasFlag(FileAttributes.Hidden);

    private static List<HiddenDesktopItem> Ledger(TransferResult result) => result.Outcomes
        .Where(o => o.Status == TransferStatus.Done && o.Operation.Kind == TransferKind.HideOnDesktop)
        .Select(o => new HiddenDesktopItem { ReferencePath = o.FinalPath!, OriginalPath = o.Operation.Source, WasHiddenBefore = o.OriginalWasHidden })
        .ToList();

    [Fact]
    public void File_StaysInPlace_IsHidden_AndBoxGetsAShortcut()
    {
        string original = _temp.File("Desktop/report.docx", "data");

        var plan = _service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true);
        var result = _service.Execute(plan);

        var op = Assert.Single(plan.Operations);
        Assert.Equal(TransferKind.HideOnDesktop, op.Kind);
        Assert.Equal("report.docx.lnk", op.TargetName);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal("data", File.ReadAllText(original)); // same path, same content
        Assert.True(IsHidden(original));
        Assert.Equal("shortcut->" + original, File.ReadAllText(Path.Combine(_folder, "report.docx.lnk")));
        Assert.False(result.Outcomes[0].OriginalWasHidden);
        Assert.Contains(original, _notified);
        Assert.Single(_journal.Records);
    }

    [Fact]
    public void DesktopShortcut_IsCopiedIntoTheBox()
    {
        string original = _temp.File("Desktop/Chrome.lnk", "lnk bytes");

        var result = _service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true));

        Assert.Equal(1, result.Succeeded);
        Assert.True(IsHidden(original));
        Assert.Equal("lnk bytes", File.ReadAllText(Path.Combine(_folder, "Chrome.lnk")));
    }

    [Fact]
    public void Folder_IsHiddenToo()
    {
        string original = _temp.Dir("Desktop/Project");
        _temp.File("Desktop/Project/a.txt");

        var result = _service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true));

        Assert.Equal(1, result.Succeeded);
        Assert.True(new DirectoryInfo(original).Attributes.HasFlag(FileAttributes.Hidden));
        Assert.True(File.Exists(Path.Combine(original, "a.txt")));
        Assert.True(File.Exists(Path.Combine(_folder, "Project.lnk")));
    }

    [Fact]
    public void AlreadyHiddenOriginal_IsRecordedAsSuch()
    {
        string original = _temp.File("Desktop/secret.txt");
        File.SetAttributes(original, FileAttributes.Hidden);

        var result = _service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true));

        Assert.True(result.Outcomes[0].OriginalWasHidden);
        Assert.DoesNotContain(original, _notified);
    }

    [Fact]
    public void ItemsFromElsewhere_AreNeverHidden()
    {
        string elsewhere = _temp.File("Documents/notes.txt");

        var plan = _service.PlanAdd([elsewhere], _folder, DesktopDropAction.Move, hideOnDesktop: true);
        _service.Execute(plan);

        Assert.Equal(TransferKind.CreateShortcut, plan.Operations[0].Kind);
        Assert.False(IsHidden(elsewhere));
    }

    [Fact]
    public void RestoreToDesktop_ShowsOriginalAndRemovesTheReference()
    {
        string hiddenOriginal = _temp.File("Desktop/report.docx", "data");
        var ledger = Ledger(_service.Execute(_service.PlanAdd([hiddenOriginal], _folder, DesktopDropAction.Move, hideOnDesktop: true)));
        string movedFile = Path.Combine(_folder, "moved.txt");
        File.WriteAllText(movedFile, "m");

        var plan = _service.PlanRestoreToDesktop([_folder], ledger);
        var result = _service.Execute(plan);

        Assert.Contains(plan.Operations, o => o.Kind == TransferKind.UnhideOriginal && o.OriginalPath == hiddenOriginal);
        Assert.Equal(2, result.Succeeded);
        Assert.False(IsHidden(hiddenOriginal));
        Assert.Equal("data", File.ReadAllText(hiddenOriginal));
        Assert.False(File.Exists(Path.Combine(_folder, "report.docx.lnk")));
        Assert.Equal("m", File.ReadAllText(Path.Combine(_desktop, "moved.txt")));
        Assert.False(File.Exists(Path.Combine(_desktop, "report.docx.lnk"))); // no duplicate on the Desktop
    }

    [Fact]
    public void Restore_KeepsAUserHiddenOriginalHidden()
    {
        string original = _temp.File("Desktop/secret.txt");
        File.SetAttributes(original, FileAttributes.Hidden);
        var ledger = Ledger(_service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true)));

        _service.Execute(_service.PlanRestoreToDesktop([_folder], ledger));

        Assert.True(IsHidden(original));
        Assert.Empty(Directory.EnumerateFiles(_folder));
    }

    [Fact]
    public void Restore_WhenOriginalIsGone_MovesTheReferenceInsteadOfDeletingIt()
    {
        string original = _temp.File("Desktop/Chrome.lnk", "lnk bytes");
        var ledger = Ledger(_service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true)));
        File.SetAttributes(original, FileAttributes.Normal);
        File.Delete(original); // deleted outside SimpleFences

        var result = _service.Execute(_service.PlanRestoreToDesktop([_folder], ledger));

        Assert.Equal(1, result.Succeeded);
        Assert.Equal("lnk bytes", File.ReadAllText(Path.Combine(_desktop, "Chrome.lnk")));
    }

    [Fact]
    public void RestoreVisibility_UnhidesOnlyWhatSimpleFencesHid()
    {
        string ours = _temp.File("Desktop/ours.txt");
        string users = _temp.File("Desktop/users.txt");
        File.SetAttributes(ours, FileAttributes.Hidden);
        File.SetAttributes(users, FileAttributes.Hidden);

        bool changedOurs = _service.RestoreVisibility(new HiddenDesktopItem { ReferencePath = "x", OriginalPath = ours });
        bool changedUsers = _service.RestoreVisibility(new HiddenDesktopItem { ReferencePath = "y", OriginalPath = users, WasHiddenBefore = true });

        Assert.True(changedOurs);
        Assert.False(IsHidden(ours));
        Assert.False(changedUsers);
        Assert.True(IsHidden(users));
    }

    [Fact]
    public void ReferenceOutsideTheStorage_IsNeverDeleted()
    {
        string outside = _temp.File("Elsewhere/look-alike.lnk", "keep");
        var ledger = new List<HiddenDesktopItem> { new() { ReferencePath = outside, OriginalPath = _temp.File("Desktop/x.txt") } };

        var plan = _service.PlanMoveTo([outside], _desktop, ledger);
        _service.Execute(plan);

        Assert.Equal(TransferKind.Move, plan.Operations[0].Kind);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(_desktop, "look-alike.lnk")));
    }

    [Fact]
    public void Validator_DropsBrokenAndDuplicatedRecords()
    {
        var config = new AppConfig
        {
            HiddenItems =
            [
                new() { ReferencePath = @"C:\b\a.lnk", OriginalPath = @"C:\d\a.txt" },
                new() { ReferencePath = @"C:\B\A.LNK", OriginalPath = @"C:\d\a.txt" },
                new() { ReferencePath = "", OriginalPath = @"C:\d\b.txt" },
            ],
        };

        ConfigValidator.Normalize(config);

        Assert.Single(config.HiddenItems);
    }

    [Fact]
    public void HiddenItems_SurviveSaveAndLoad()
    {
        var paths = new AppPaths(_temp.Combine("data"));
        var config = new AppConfig();
        config.Settings.HideOnDesktop = true;
        config.HiddenItems.Add(new HiddenDesktopItem { ReferencePath = @"C:\b\a.lnk", OriginalPath = @"C:\d\a.txt", OriginalIsShortcut = false });

        new ConfigStore(paths).Save(config);
        var loaded = new ConfigStore(paths).Load().Config;

        Assert.True(loaded.Settings.HideOnDesktop);
        var item = Assert.Single(loaded.HiddenItems);
        Assert.Equal(@"C:\d\a.txt", item.OriginalPath);
    }
}
