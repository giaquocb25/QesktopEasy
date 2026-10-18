using SimpleFences.Core.FileOps;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.Core;

/// <summary>Stands in for the UAC-elevated helper: applies through the real narrow rules, or declines.</summary>
internal sealed class FakeElevated : IElevatedAttributeEditor
{
    private readonly string _allowedFolder;

    public FakeElevated(string allowedFolder, bool approve)
    {
        _allowedFolder = allowedFolder;
        Approve = approve;
    }

    public bool Approve { get; set; }

    public int Calls { get; private set; }

    public IReadOnlySet<string> Apply(IReadOnlyList<AttributeChange> changes)
    {
        Calls++;
        return Approve
            ? ProtectedAttributes.Apply(changes, _allowedFolder).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>();
    }
}

/// <summary>"Hide completely" (Hidden + System) and Public Desktop items.</summary>
public sealed class HideCompletelyTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly string _desktop;
    private readonly string _public;
    private readonly string _folder;
    private readonly FakeElevated _elevated;
    private readonly FileTransferService _service;

    public HideCompletelyTests()
    {
        _desktop = _temp.Dir("Desktop");
        _public = _temp.Dir("Public");
        var storage = new BoxStorage(_desktop, "SimpleFences", _public);
        storage.EnsureRoot("readme");
        _folder = storage.EnsureBoxFolder(BoxModel.Create("A", new(0, 0, 300, 200)));
        _elevated = new FakeElevated(_public, approve: true);
        _service = new FileTransferService(storage, new FakeShortcutWriter(), elevated: _elevated);
    }

    public void Dispose() => _temp.Dispose();

    private static FileAttributes Attr(string path) => File.GetAttributes(path);

    private static List<HiddenDesktopItem> Ledger(TransferResult result) => result.Outcomes
        .Where(o => o.Status == TransferStatus.Done && o.Operation.Kind == TransferKind.HideOnDesktop && !o.NotHidden)
        .Select(o => new HiddenDesktopItem
        {
            ReferencePath = o.FinalPath!,
            OriginalPath = o.Operation.Source,
            WasHiddenBefore = o.OriginalWasHidden,
            AddedSystem = o.AddedSystem,
            IsPublic = o.Operation.Elevated,
        })
        .ToList();

    [Fact]
    public void SuperHide_SetsHiddenAndSystem_AndRestoreRemovesBoth()
    {
        string original = _temp.File("Desktop/Discord.lnk", "lnk");

        var result = _service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true, superHide: true));

        Assert.True(Attr(original).HasFlag(FileAttributes.Hidden));
        Assert.True(Attr(original).HasFlag(FileAttributes.System));
        Assert.True(result.Outcomes[0].AddedSystem);

        _service.Execute(_service.PlanRestoreToDesktop([_folder], Ledger(result)));

        Assert.False(Attr(original).HasFlag(FileAttributes.Hidden));
        Assert.False(Attr(original).HasFlag(FileAttributes.System));
    }

    [Fact]
    public void ExistingSystemAttribute_IsNeverRemoved()
    {
        string original = _temp.File("Desktop/tool.lnk", "lnk");
        File.SetAttributes(original, FileAttributes.System);

        var result = _service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true, superHide: true));
        Assert.False(result.Outcomes[0].AddedSystem);

        _service.Execute(_service.PlanRestoreToDesktop([_folder], Ledger(result)));

        Assert.False(Attr(original).HasFlag(FileAttributes.Hidden));
        Assert.True(Attr(original).HasFlag(FileAttributes.System));
    }

    [Fact]
    public void ApplySuperHide_UpgradesAndDowngradesExistingItems()
    {
        string original = _temp.File("Desktop/Coc Coc.lnk", "lnk");
        var ledger = Ledger(_service.Execute(_service.PlanAdd([original], _folder, DesktopDropAction.Move, hideOnDesktop: true, superHide: false)));
        Assert.False(Attr(original).HasFlag(FileAttributes.System));

        Assert.Equal(1, _service.ApplySuperHide(ledger, superHide: true));
        Assert.True(Attr(original).HasFlag(FileAttributes.System));
        Assert.True(ledger[0].AddedSystem);
        Assert.Equal(0, _service.ApplySuperHide(ledger, superHide: true));

        Assert.Equal(1, _service.ApplySuperHide(ledger, superHide: false));
        Assert.False(Attr(original).HasFlag(FileAttributes.System));
        Assert.True(Attr(original).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void PublicDesktopItems_AreHiddenWithOneElevation()
    {
        string chrome = _temp.File("Public/Google Chrome.lnk", "chrome");
        string edge = _temp.File("Public/Microsoft Edge.lnk", "edge");
        string own = _temp.File("Desktop/Zalo.lnk", "zalo");

        var plan = _service.PlanAdd([chrome, edge, own], _folder, DesktopDropAction.Move, hideOnDesktop: true, superHide: true, hidePublic: true);
        var result = _service.Execute(plan);

        Assert.Equal(1, _elevated.Calls);
        Assert.Equal(3, result.Succeeded);
        Assert.All(new[] { chrome, edge, own }, p => Assert.True(Attr(p).HasFlag(FileAttributes.Hidden)));
        Assert.True(Attr(chrome).HasFlag(FileAttributes.System));
        Assert.Equal("chrome", File.ReadAllText(Path.Combine(_folder, "Google Chrome.lnk")));
        Assert.True(plan.Operations[0].Elevated);
        Assert.False(plan.Operations[2].Elevated);
    }

    [Fact]
    public void DeclinedElevation_KeepsTheCopyAndLeavesTheOriginalVisible()
    {
        _elevated.Approve = false;
        string chrome = _temp.File("Public/Google Chrome.lnk", "chrome");

        var result = _service.Execute(_service.PlanAdd([chrome], _folder, DesktopDropAction.Move, hideOnDesktop: true, hidePublic: true));

        var outcome = Assert.Single(result.Outcomes);
        Assert.Equal(TransferStatus.Done, outcome.Status);
        Assert.True(outcome.NotHidden);
        Assert.False(Attr(chrome).HasFlag(FileAttributes.Hidden));
        Assert.True(File.Exists(Path.Combine(_folder, "Google Chrome.lnk")));
        Assert.Empty(Ledger(result));
    }

    [Fact]
    public void WithoutHidePublic_PublicItemsAreOnlyCopied()
    {
        string chrome = _temp.File("Public/Google Chrome.lnk", "chrome");

        var plan = _service.PlanAdd([chrome], _folder, DesktopDropAction.Move, hideOnDesktop: true, hidePublic: false);
        _service.Execute(plan);

        Assert.Equal(TransferKind.CopyFile, plan.Operations[0].Kind);
        Assert.Equal(0, _elevated.Calls);
        Assert.False(Attr(chrome).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void ShowingPublicItems_DeclinedKeepsTheReference()
    {
        string chrome = _temp.File("Public/Google Chrome.lnk", "chrome");
        var ledger = Ledger(_service.Execute(_service.PlanAdd([chrome], _folder, DesktopDropAction.Move, hideOnDesktop: true, hidePublic: true)));
        _elevated.Approve = false;

        var result = _service.Execute(_service.PlanRestoreToDesktop([_folder], ledger));

        Assert.Equal(TransferError.AccessDenied, Assert.Single(result.Outcomes).Error);
        Assert.True(File.Exists(Path.Combine(_folder, "Google Chrome.lnk")));
        Assert.True(Attr(chrome).HasFlag(FileAttributes.Hidden));

        _elevated.Approve = true;
        var retry = _service.Execute(_service.PlanRestoreToDesktop([_folder], ledger));

        Assert.Equal(1, retry.Succeeded);
        Assert.False(Attr(chrome).HasFlag(FileAttributes.Hidden));
        Assert.False(File.Exists(Path.Combine(_folder, "Google Chrome.lnk")));
    }

    [Fact]
    public void RestoreVisibility_LeavesPublicItemsToTheUser()
    {
        string chrome = _temp.File("Public/Google Chrome.lnk");
        File.SetAttributes(chrome, FileAttributes.Hidden);

        Assert.False(_service.RestoreVisibility(new HiddenDesktopItem { ReferencePath = "gone", OriginalPath = chrome, IsPublic = true }));
        Assert.True(Attr(chrome).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void ShowAllHidden_WorksEvenWhenTheReferenceIsAlreadyGone()
    {
        string own = _temp.File("Desktop/Discord.lnk", "d");
        var ledger = Ledger(_service.Execute(_service.PlanAdd([own], _folder, DesktopDropAction.Move, hideOnDesktop: true, superHide: true)));
        File.Delete(ledger[0].ReferencePath);

        var result = _service.Execute(_service.PlanShowAllHidden(ledger));

        Assert.Equal(1, result.Succeeded);
        Assert.False(Attr(own).HasFlag(FileAttributes.Hidden));
        Assert.False(Attr(own).HasFlag(FileAttributes.System));
    }

    [Fact]
    public void ElevatedHelper_OnlyTouchesItemsDirectlyInTheAllowedFolder()
    {
        string allowed = _temp.File("Public/ok.lnk");
        string nested = _temp.File("Public/sub/nested.lnk");
        string outside = _temp.File("Desktop/outside.lnk");

        var changed = ProtectedAttributes.Apply(
            [new(allowed, true, true), new(nested, true, null), new(outside, true, null), new(Path.Combine(_public, "..", "Desktop", "outside.lnk"), true, null)],
            _public);

        Assert.Equal(allowed, Assert.Single(changed));
        Assert.True(Attr(allowed).HasFlag(FileAttributes.System));
        Assert.False(Attr(nested).HasFlag(FileAttributes.Hidden));
        Assert.False(Attr(outside).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void RequestFormat_RoundTrips()
    {
        var changes = new List<AttributeChange>
        {
            new(@"C:\Users\Public\Desktop\Google Chrome.lnk", true, true),
            new(@"C:\Users\Public\Desktop\Cốc Cốc.lnk", false, null),
            new(@"C:\Users\Public\Desktop\a|b.lnk", false, false),
        };

        var parsed = ProtectedAttributes.Parse(ProtectedAttributes.Serialize(changes) + "\ngarbage line\n");

        Assert.Equal(changes, parsed);
    }
}
