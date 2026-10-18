namespace SimpleFences.Core.FileOps;

public enum TransferKind
{
    /// <summary>Rename into the target folder (same volume; atomic).</summary>
    Move,

    /// <summary>Create a .lnk in the target folder; the source is untouched.</summary>
    CreateShortcut,

    /// <summary>Copy a small shortcut file (.lnk/.url) from outside the Desktop; the source is untouched.</summary>
    CopyFile,

    /// <summary>
    /// Leave the Desktop item where it is (same path), set its Hidden attribute, and put a reference in the
    /// box: a copy of it when it is itself a shortcut, otherwise a new shortcut to it.
    /// </summary>
    HideOnDesktop,

    /// <summary>
    /// Undo of <see cref="HideOnDesktop"/>: show the original on the Desktop again and remove the reference
    /// from the box. If the original no longer exists, the reference is moved to the Desktop instead.
    /// </summary>
    UnhideOriginal,

    Skip,
}

public enum TransferSkipReason
{
    None,
    AlreadyInTarget,
    SourceMissing,
    IsStorageRoot,
}

public enum TransferError
{
    None,
    NotFound,
    Locked,
    AccessDenied,
    PathTooLong,
    Unknown,
}

public enum TransferStatus
{
    Done,
    Skipped,
    Failed,
}

public sealed record TransferOperation(TransferKind Kind, string Source, bool SourceIsDirectory, string TargetDirectory, string TargetName, TransferSkipReason SkipReason = TransferSkipReason.None)
{
    public string TargetPath => Path.Combine(TargetDirectory, TargetName);

    /// <summary>True when the item gets a different name because of a collision.</summary>
    public bool Renamed { get; init; }

    /// <summary>For <see cref="TransferKind.UnhideOriginal"/>: the hidden item on the Desktop.</summary>
    public string? OriginalPath { get; init; }

    /// <summary>For <see cref="TransferKind.UnhideOriginal"/>: the original was hidden by the user before, so it stays hidden.</summary>
    public bool KeepOriginalHidden { get; init; }

    /// <summary>For <see cref="TransferKind.HideOnDesktop"/>: also set the System attribute ("hide completely").</summary>
    public bool SuperHide { get; init; }

    /// <summary>For <see cref="TransferKind.UnhideOriginal"/>: SimpleFences added the System attribute and removes it again.</summary>
    public bool RemoveSystem { get; init; }

    /// <summary>The original is on the Public Desktop: its attributes are changed through one elevated (UAC) step.</summary>
    public bool Elevated { get; init; }
}

public sealed class TransferPlan
{
    public TransferPlan(IReadOnlyList<TransferOperation> operations)
    {
        Operations = operations;
    }

    public IReadOnlyList<TransferOperation> Operations { get; }

    public IEnumerable<TransferOperation> Actionable => Operations.Where(o => o.Kind != TransferKind.Skip);

    public int ActionableCount => Operations.Count(o => o.Kind != TransferKind.Skip);

    public int CountOf(TransferKind kind) => Operations.Count(o => o.Kind == kind);

    public bool IsEmpty => ActionableCount == 0;

    /// <summary>A plan containing only the given (still actionable) operations, e.g. after the user unticks some.</summary>
    public TransferPlan Subset(Func<TransferOperation, bool> keep) => new(Operations.Where(keep).ToList());
}

public sealed record TransferOutcome(TransferOperation Operation, TransferStatus Status, string? FinalPath, TransferError Error, string? Message)
{
    /// <summary>For <see cref="TransferKind.HideOnDesktop"/>: the original already had the Hidden attribute.</summary>
    public bool OriginalWasHidden { get; init; }

    /// <summary>For <see cref="TransferKind.HideOnDesktop"/>: SimpleFences added the System attribute.</summary>
    public bool AddedSystem { get; init; }

    /// <summary>
    /// For <see cref="TransferKind.HideOnDesktop"/> on the Public Desktop: the elevation was declined, so the
    /// box only got a copy and the original stays visible.
    /// </summary>
    public bool NotHidden { get; init; }
}

/// <summary>An attribute change for an item SimpleFences may not modify itself (Public Desktop).</summary>
/// <param name="System">True/false sets/clears the System attribute; null leaves it unchanged.</param>
public sealed record AttributeChange(string Path, bool Hidden, bool? System);

/// <summary>Applies attribute changes with administrator rights after the user approves one UAC prompt.</summary>
public interface IElevatedAttributeEditor
{
    /// <returns>The paths that were actually changed (empty if the user declined).</returns>
    IReadOnlySet<string> Apply(IReadOnlyList<AttributeChange> changes);
}

public sealed class TransferResult
{
    public TransferResult(IReadOnlyList<TransferOutcome> outcomes)
    {
        Outcomes = outcomes;
    }

    public IReadOnlyList<TransferOutcome> Outcomes { get; }

    public int Succeeded => Outcomes.Count(o => o.Status == TransferStatus.Done);

    public int Failed => Outcomes.Count(o => o.Status == TransferStatus.Failed);

    public int Skipped => Outcomes.Count(o => o.Status == TransferStatus.Skipped);
}

/// <summary>Writes a .lnk file (implemented with IShellLink in SimpleFences.Shell).</summary>
public interface IShortcutWriter
{
    void CreateShortcut(string shortcutPath, string targetPath);
}

public sealed record MoveRecord(DateTimeOffset Time, string Operation, string Source, string Destination);

/// <summary>Append-only audit trail of every file operation (moves.log).</summary>
public interface IMoveJournal
{
    void Record(MoveRecord record);
}
