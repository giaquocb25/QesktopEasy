using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;

namespace SimpleFences.Core.FileOps;

/// <summary>
/// Plans and performs every file operation SimpleFences does. Rules (ADR 0002):
/// only items directly on the user's Desktop or in another box are moved (same-volume renames);
/// everything else gets a shortcut; nothing is ever overwritten or deleted.
/// In "hide on Desktop" mode Desktop items never move: only their Hidden (and optionally System)
/// attribute changes, and only the attributes SimpleFences added are removed again.
/// Planning is separate from execution so the user can preview and confirm.
/// </summary>
public sealed class FileTransferService
{
    private const int MaxNameRetries = 5;
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorAccessDenied = 5;
    private const int ErrorFileExists = 80;
    private const int ErrorAlreadyExists = 183;

    private readonly BoxStorage _storage;
    private readonly IShortcutWriter _shortcuts;
    private readonly IMoveJournal? _journal;
    private readonly Action<string>? _attributesChanged;
    private readonly IElevatedAttributeEditor? _elevated;

    /// <param name="attributesChanged">Called after an item is hidden or shown again (lets Explorer refresh the Desktop).</param>
    /// <param name="elevated">Changes attributes of Public Desktop items after one UAC approval; null disables that.</param>
    public FileTransferService(
        BoxStorage storage, IShortcutWriter shortcuts, IMoveJournal? journal = null, Action<string>? attributesChanged = null, IElevatedAttributeEditor? elevated = null)
    {
        _storage = storage;
        _shortcuts = shortcuts;
        _journal = journal;
        _attributesChanged = attributesChanged;
        _elevated = elevated;
    }

    /// <summary>Plans adding dropped/selected paths to a box folder.</summary>
    /// <param name="hideOnDesktop">Desktop items stay in place and are hidden there; the box gets a reference.</param>
    /// <param name="superHide">Also set the System attribute so items stay hidden when Explorer shows hidden items.</param>
    /// <param name="hidePublic">Also hide Public Desktop items (needs one UAC approval per operation).</param>
    public TransferPlan PlanAdd(
        IEnumerable<string> sources, string boxFolder, DesktopDropAction desktopAction, bool hideOnDesktop = false, bool superHide = false, bool hidePublic = false)
    {
        boxFolder = PathUtil.Normalize(boxFolder);
        var operations = new List<TransferOperation>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Exists(string p) => reserved.Contains(p) || NameCollision.PathExists(p);

        foreach (string raw in sources.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string source = PathUtil.Normalize(raw);
            bool isDirectory = Directory.Exists(source);
            string parent = Path.GetDirectoryName(source) ?? string.Empty;
            string fileName = Path.GetFileName(source);

            if (!isDirectory && !File.Exists(source))
            {
                operations.Add(Skip(source, boxFolder, fileName, TransferSkipReason.SourceMissing));
                continue;
            }

            if (PathUtil.AreEqual(source, _storage.RootPath) || PathUtil.IsSameOrInside(boxFolder, source) && PathUtil.IsSameOrInside(source, _storage.RootPath))
            {
                operations.Add(Skip(source, boxFolder, fileName, TransferSkipReason.IsStorageRoot));
                continue;
            }

            if (PathUtil.AreEqual(parent, boxFolder))
            {
                operations.Add(Skip(source, boxFolder, fileName, TransferSkipReason.AlreadyInTarget));
                continue;
            }

            bool isShortcutFile = !isDirectory && BoxItem.IsShortcutFileName(fileName);
            bool elevated = false;
            TransferKind kind;
            if (_storage.IsBoxFolder(parent))
            {
                kind = TransferKind.Move; // between boxes
            }
            else if (PathUtil.AreEqual(parent, _storage.DesktopPath) && !PathUtil.IsSameOrInside(_storage.RootPath, source))
            {
                kind = hideOnDesktop ? TransferKind.HideOnDesktop
                    : desktopAction == DesktopDropAction.Move ? TransferKind.Move
                    : isShortcutFile ? TransferKind.CopyFile : TransferKind.CreateShortcut;
            }
            else if (hideOnDesktop && hidePublic && _elevated is not null && _storage.PublicDesktopPath is { } publicDesktop && PathUtil.AreEqual(parent, publicDesktop))
            {
                // Shared with every account and protected: hidden through one elevated step, never moved.
                kind = TransferKind.HideOnDesktop;
                elevated = true;
            }
            else
            {
                // Public Desktop, other folders, other drives: never move the original.
                kind = isShortcutFile ? TransferKind.CopyFile : TransferKind.CreateShortcut;
            }

            bool needsNewShortcut = kind == TransferKind.CreateShortcut || (kind == TransferKind.HideOnDesktop && !isShortcutFile);
            string desiredName = needsNewShortcut ? ShortcutNameFor(source) : fileName;
            bool targetIsDirectory = kind == TransferKind.Move && isDirectory;
            string target = NameCollision.GetAvailablePath(boxFolder, desiredName, targetIsDirectory, Exists);
            reserved.Add(target);
            operations.Add(new TransferOperation(kind, source, isDirectory, boxFolder, Path.GetFileName(target))
            {
                Renamed = !string.Equals(Path.GetFileName(target), desiredName, StringComparison.OrdinalIgnoreCase),
                SuperHide = kind == TransferKind.HideOnDesktop && superHide,
                Elevated = elevated,
            });
        }

        return new TransferPlan(operations);
    }

    /// <summary>Plans moving every item of the given box folders back to the Desktop.</summary>
    /// <param name="hiddenItems">References of hidden Desktop items: those are shown again instead of moved.</param>
    public TransferPlan PlanRestoreToDesktop(IEnumerable<string> boxFolders, IReadOnlyCollection<HiddenDesktopItem>? hiddenItems = null) =>
        PlanMoveTo(boxFolders.SelectMany(f => BoxFolderScanner.Scan(f, includeHidden: true)).Select(i => i.FullPath), _storage.DesktopPath, hiddenItems);

    /// <summary>Plans moving specific items (e.g. the selected tiles of a box) into a folder, keeping both on name clashes.</summary>
    /// <param name="hiddenItems">When moving to the Desktop, references of hidden Desktop items become "show the original again".</param>
    public TransferPlan PlanMoveTo(IEnumerable<string> sources, string targetDirectory, IReadOnlyCollection<HiddenDesktopItem>? hiddenItems = null)
    {
        targetDirectory = PathUtil.Normalize(targetDirectory);
        bool toDesktop = PathUtil.AreEqual(targetDirectory, _storage.DesktopPath);
        var hiddenByReference = (hiddenItems ?? [])
            .GroupBy(h => PathUtil.Normalize(h.ReferencePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var operations = new List<TransferOperation>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Exists(string p) => reserved.Contains(p) || NameCollision.PathExists(p);

        foreach (string raw in sources.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string source = PathUtil.Normalize(raw);
            string name = Path.GetFileName(source);
            bool isDirectory = Directory.Exists(source);
            if (!isDirectory && !File.Exists(source))
            {
                operations.Add(Skip(source, targetDirectory, name, TransferSkipReason.SourceMissing));
                continue;
            }

            if (PathUtil.AreEqual(Path.GetDirectoryName(source), targetDirectory))
            {
                operations.Add(Skip(source, targetDirectory, name, TransferSkipReason.AlreadyInTarget));
                continue;
            }

            if (toDesktop && hiddenByReference.TryGetValue(source, out var hidden) && _storage.IsInsideStorage(source))
            {
                operations.Add(UnhideOperation(hidden, source, isDirectory, targetDirectory, Exists, reserved));
                continue;
            }

            string target = NameCollision.GetAvailablePath(targetDirectory, name, isDirectory, Exists);
            reserved.Add(target);
            operations.Add(new TransferOperation(TransferKind.Move, source, isDirectory, targetDirectory, Path.GetFileName(target))
            {
                Renamed = !string.Equals(Path.GetFileName(target), name, StringComparison.OrdinalIgnoreCase),
            });
        }

        return new TransferPlan(operations);
    }

    /// <summary>"Show every hidden icon again": one operation per hidden item, even if its reference is already gone.</summary>
    public TransferPlan PlanShowAllHidden(IEnumerable<HiddenDesktopItem> hiddenItems)
    {
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Exists(string p) => reserved.Contains(p) || NameCollision.PathExists(p);
        var operations = hiddenItems
            .Select(h => UnhideOperation(h, PathUtil.Normalize(h.ReferencePath), false, _storage.DesktopPath, Exists, reserved))
            .ToList();
        return new TransferPlan(operations);
    }

    /// <summary>
    /// Shows a hidden Desktop item again because its reference left the boxes in some other way
    /// (deleted or moved in Explorer). Items the user had hidden themselves stay hidden. Public Desktop
    /// items need elevation and are left to an explicit user action.
    /// </summary>
    /// <returns>True if the attributes were changed.</returns>
    public bool RestoreVisibility(HiddenDesktopItem item)
    {
        if (item.WasHiddenBefore || item.IsPublic)
        {
            return false;
        }

        try
        {
            bool changed = ClearAttributes(item.OriginalPath, clearHidden: true, clearSystem: item.AddedSystem);
            if (changed)
            {
                Record("Unhide", item.ReferencePath, item.OriginalPath);
            }

            return changed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not show '{item.OriginalPath}' again.", ex);
            return false;
        }
    }

    /// <summary>
    /// Brings items hidden by SimpleFences on the user's own Desktop in line with the "hide completely"
    /// setting: adds the System attribute, or removes it where SimpleFences added it. Public Desktop items
    /// (need elevation) and items the user hid themselves are left alone.
    /// </summary>
    /// <returns>Number of items changed; the records are updated in place.</returns>
    public int ApplySuperHide(IEnumerable<HiddenDesktopItem> hiddenItems, bool superHide)
    {
        int changed = 0;
        foreach (var item in hiddenItems.Where(h => !h.IsPublic && !h.WasHiddenBefore))
        {
            try
            {
                if (!File.Exists(item.OriginalPath) && !Directory.Exists(item.OriginalPath))
                {
                    continue;
                }

                var attributes = File.GetAttributes(item.OriginalPath);
                if (superHide && !item.AddedSystem && !attributes.HasFlag(FileAttributes.System))
                {
                    File.SetAttributes(item.OriginalPath, attributes | FileAttributes.System);
                    item.AddedSystem = true;
                }
                else if (!superHide && item.AddedSystem)
                {
                    File.SetAttributes(item.OriginalPath, attributes & ~FileAttributes.System);
                    item.AddedSystem = false;
                }
                else
                {
                    continue;
                }

                _attributesChanged?.Invoke(item.OriginalPath);
                changed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Could not update the System attribute of '{item.OriginalPath}'.", ex);
            }
        }

        return changed;
    }

    /// <summary>
    /// Executes a plan item by item. A failing item never stops the rest. Operations on the Public Desktop
    /// are collected and applied in one elevated step at the end (one UAC prompt for the whole plan).
    /// </summary>
    public TransferResult Execute(TransferPlan plan)
    {
        var outcomes = new TransferOutcome?[plan.Operations.Count];
        var pending = new List<PendingElevated>();
        var changes = new List<AttributeChange>();

        for (int i = 0; i < plan.Operations.Count; i++)
        {
            var op = plan.Operations[i];
            if (op.Kind == TransferKind.Skip)
            {
                outcomes[i] = new TransferOutcome(op, TransferStatus.Skipped, null, TransferError.None, op.SkipReason.ToString());
                continue;
            }

            try
            {
                if (op.Elevated && op.Kind is TransferKind.HideOnDesktop or TransferKind.UnhideOriginal)
                {
                    // Completed after the single elevated step, unless nothing needs elevation.
                    if (PrepareElevated(op, i, pending, changes) is { } immediate)
                    {
                        outcomes[i] = immediate;
                    }

                    continue;
                }

                bool wasHidden = false, addedSystem = false;
                string final = op.Kind switch
                {
                    TransferKind.Move => DoMove(op),
                    TransferKind.CopyFile => DoCopy(op),
                    TransferKind.CreateShortcut => DoShortcut(op),
                    TransferKind.HideOnDesktop => DoHideOnDesktop(op, out wasHidden, out addedSystem),
                    TransferKind.UnhideOriginal => DoUnhideOriginal(op),
                    _ => throw new InvalidOperationException(op.Kind.ToString()),
                };
                Record(op.Kind.ToString(), op.Source, final);
                outcomes[i] = new TransferOutcome(op, TransferStatus.Done, final, TransferError.None, null)
                {
                    OriginalWasHidden = wasHidden,
                    AddedSystem = addedSystem,
                };
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                outcomes[i] = Failure(op, ex);
            }
        }

        if (pending.Count > 0)
        {
            CompleteElevated(plan, pending, changes, outcomes);
        }

        return new TransferResult(outcomes.Select(o => o!).ToList());
    }

    public static TransferError Classify(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => TransferError.NotFound,
        PathTooLongException => TransferError.PathTooLong,
        UnauthorizedAccessException or System.Security.SecurityException => TransferError.AccessDenied,
        IOException io when (io.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation => TransferError.Locked,
        IOException io when (io.HResult & 0xFFFF) is ErrorAccessDenied => TransferError.AccessDenied,
        _ => TransferError.Unknown,
    };

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException;

    private static TransferOutcome Failure(TransferOperation op, Exception ex)
    {
        var error = Classify(ex);
        Log.Warn($"{op.Kind} failed ({error}): '{op.Source}' → '{op.TargetPath}'", ex);
        return new TransferOutcome(op, TransferStatus.Failed, null, error, ex.Message);
    }

    private static TransferOperation UnhideOperation(
        HiddenDesktopItem hidden, string reference, bool isDirectory, string desktop, Func<string, bool> exists, HashSet<string> reserved)
    {
        // The file never left the Desktop: show it again and drop the box's reference. The target name is
        // only used if the original has disappeared and the reference is moved instead.
        string fallback = NameCollision.GetAvailablePath(desktop, Path.GetFileName(reference), isDirectory, exists);
        reserved.Add(fallback);
        return new TransferOperation(TransferKind.UnhideOriginal, reference, isDirectory, desktop, Path.GetFileName(fallback))
        {
            OriginalPath = hidden.OriginalPath,
            KeepOriginalHidden = hidden.WasHiddenBefore,
            RemoveSystem = hidden.AddedSystem,
            Elevated = hidden.IsPublic,
        };
    }

    private static string ShortcutNameFor(string source)
    {
        string name = Path.GetFileName(source);
        if (string.IsNullOrEmpty(name))
        {
            // Drive root such as "D:\".
            name = new string(source.Where(char.IsLetterOrDigit).ToArray()) + " drive";
        }

        return name + ".lnk";
    }

    private static TransferOperation Skip(string source, string target, string name, TransferSkipReason reason) =>
        new(TransferKind.Skip, source, false, target, name, reason);

    private static bool IsAlreadyExists(IOException ex) => (ex.HResult & 0xFFFF) is ErrorFileExists or ErrorAlreadyExists;

    private static bool PathExists(string? path) => !string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path));

    private string DoMove(TransferOperation op)
    {
        bool isDirectory = Directory.Exists(op.Source);
        if (!isDirectory && !File.Exists(op.Source))
        {
            throw new FileNotFoundException("Source no longer exists.", op.Source);
        }

        return WithFreeName(op, isDirectory, target =>
        {
            if (isDirectory)
            {
                Directory.Move(op.Source, target);
            }
            else
            {
                File.Move(op.Source, target, overwrite: false);
            }
        });
    }

    private string DoCopy(TransferOperation op) =>
        WithFreeName(op, false, target => File.Copy(op.Source, target, overwrite: false));

    private string DoShortcut(TransferOperation op)
    {
        if (!File.Exists(op.Source) && !Directory.Exists(op.Source))
        {
            throw new FileNotFoundException("Source no longer exists.", op.Source);
        }

        // IShellLink overwrites on save, so write to a private temp name and rename without overwrite.
        string temp = Path.Combine(op.TargetDirectory, $"{BoxFolderScanner.TempPrefix}{Guid.NewGuid():N}.lnk");
        try
        {
            _shortcuts.CreateShortcut(temp, op.Source);
            return WithFreeName(op, false, target => File.Move(temp, target, overwrite: false));
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    /// <summary>The box's stand-in: a copy when the original is a shortcut, otherwise a new shortcut to it.</summary>
    private string CreateReference(TransferOperation op)
    {
        bool isDirectory = Directory.Exists(op.Source);
        if (!isDirectory && !File.Exists(op.Source))
        {
            throw new FileNotFoundException("Source no longer exists.", op.Source);
        }

        return !isDirectory && BoxItem.IsShortcutFileName(op.Source) ? DoCopy(op) : DoShortcut(op);
    }

    /// <summary>Creates the box reference first, then hides the original; if hiding fails the fresh reference is removed.</summary>
    private string DoHideOnDesktop(TransferOperation op, out bool wasHidden, out bool addedSystem)
    {
        string reference = CreateReference(op);
        try
        {
            var attributes = File.GetAttributes(op.Source);
            wasHidden = attributes.HasFlag(FileAttributes.Hidden);
            addedSystem = !wasHidden && op.SuperHide && !attributes.HasFlag(FileAttributes.System);
            if (!wasHidden)
            {
                var hidden = attributes | FileAttributes.Hidden;
                if (addedSystem)
                {
                    hidden |= FileAttributes.System;
                }

                File.SetAttributes(op.Source, hidden);
                _attributesChanged?.Invoke(op.Source);
            }

            return reference;
        }
        catch
        {
            // Nothing half-done: the reference was created by this operation a moment ago.
            if (File.Exists(reference))
            {
                File.Delete(reference);
            }

            throw;
        }
    }

    private string DoUnhideOriginal(TransferOperation op)
    {
        string? original = op.OriginalPath;
        if (!PathExists(original))
        {
            // The original is gone: the reference is now the only copy, so it is moved, never deleted.
            return PathExists(op.Source) ? DoMove(op) : op.Source;
        }

        ClearAttributes(original!, clearHidden: !op.KeepOriginalHidden, clearSystem: op.RemoveSystem);
        DeleteReference(op.Source);
        return original!;
    }

    /// <summary>
    /// The reference is SimpleFences' own shortcut (or a copy of a shortcut that is still on the Desktop);
    /// it is removed only from inside the box storage.
    /// </summary>
    private void DeleteReference(string reference)
    {
        if (_storage.IsInsideStorage(reference) && File.Exists(reference))
        {
            File.Delete(reference);
        }
    }

    private bool ClearAttributes(string path, bool clearHidden, bool clearSystem)
    {
        if (!PathExists(path))
        {
            return false;
        }

        var before = File.GetAttributes(path);
        var after = before;
        if (clearHidden)
        {
            after &= ~FileAttributes.Hidden;
        }

        if (clearSystem)
        {
            after &= ~FileAttributes.System;
        }

        if (after == before)
        {
            return false;
        }

        File.SetAttributes(path, after);
        _attributesChanged?.Invoke(path);
        return true;
    }

    /// <summary>First pass for a Public Desktop operation. Returns an outcome when it completes without elevation.</summary>
    private TransferOutcome? PrepareElevated(TransferOperation op, int index, List<PendingElevated> pending, List<AttributeChange> changes)
    {
        if (op.Kind == TransferKind.HideOnDesktop)
        {
            string reference = CreateReference(op);
            var attributes = File.GetAttributes(op.Source);
            bool wasHidden = attributes.HasFlag(FileAttributes.Hidden);
            bool addSystem = !wasHidden && op.SuperHide && !attributes.HasFlag(FileAttributes.System);
            changes.Add(new AttributeChange(op.Source, Hidden: true, System: addSystem ? true : null));
            pending.Add(new PendingElevated(index, reference, wasHidden, addSystem));
            return null;
        }

        if (!PathExists(op.OriginalPath))
        {
            string final = DoUnhideOriginal(op); // nothing to un-hide: move the only remaining copy
            Record(op.Kind.ToString(), op.Source, final);
            return new TransferOutcome(op, TransferStatus.Done, final, TransferError.None, null);
        }

        changes.Add(new AttributeChange(op.OriginalPath!, Hidden: op.KeepOriginalHidden, System: op.RemoveSystem ? false : null));
        pending.Add(new PendingElevated(index, null, false, false));
        return null;
    }

    /// <summary>One UAC prompt for all Public Desktop changes, then finishes each operation according to the result.</summary>
    private void CompleteElevated(TransferPlan plan, List<PendingElevated> pending, List<AttributeChange> changes, TransferOutcome?[] outcomes)
    {
        IReadOnlySet<string> applied;
        try
        {
            applied = _elevated?.Apply(changes) ?? new HashSet<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("The elevated attribute change failed.", ex);
            applied = new HashSet<string>();
        }

        var done = new HashSet<string>(applied.Select(PathUtil.Normalize), StringComparer.OrdinalIgnoreCase);
        foreach (var p in pending)
        {
            var op = plan.Operations[p.Index];
            if (op.Kind == TransferKind.HideOnDesktop)
            {
                bool hidden = done.Contains(PathUtil.Normalize(op.Source));
                if (hidden)
                {
                    _attributesChanged?.Invoke(op.Source);
                }

                // Declined or failed: the box keeps its copy and the original simply stays visible.
                Record(hidden ? op.Kind.ToString() : TransferKind.CopyFile.ToString(), op.Source, p.Reference!);
                outcomes[p.Index] = new TransferOutcome(op, TransferStatus.Done, p.Reference, TransferError.None, null)
                {
                    OriginalWasHidden = p.WasHidden,
                    AddedSystem = hidden && p.AddSystem,
                    NotHidden = !hidden,
                };
                continue;
            }

            if (!done.Contains(PathUtil.Normalize(op.OriginalPath!)))
            {
                // Without elevation the original cannot be shown, so the reference must stay as well.
                outcomes[p.Index] = new TransferOutcome(op, TransferStatus.Failed, null, TransferError.AccessDenied, "Administrator approval was not given.");
                continue;
            }

            _attributesChanged?.Invoke(op.OriginalPath!);
            try
            {
                DeleteReference(op.Source);
                Record(op.Kind.ToString(), op.Source, op.OriginalPath!);
                outcomes[p.Index] = new TransferOutcome(op, TransferStatus.Done, op.OriginalPath, TransferError.None, null);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                outcomes[p.Index] = Failure(op, ex);
            }
        }
    }

    /// <summary>Runs the operation against the planned name, picking a new free name if one appeared meanwhile.</summary>
    private static string WithFreeName(TransferOperation op, bool isDirectory, Action<string> action)
    {
        string target = op.TargetPath;
        for (int attempt = 0; ; attempt++)
        {
            if (NameCollision.PathExists(target))
            {
                target = NameCollision.GetAvailablePath(op.TargetDirectory, op.TargetName, isDirectory);
            }

            try
            {
                action(target);
                return target;
            }
            catch (IOException ex) when (IsAlreadyExists(ex) && attempt < MaxNameRetries)
            {
                // Someone created the name between the check and the operation; try the next one.
            }
        }
    }

    private void Record(string operation, string source, string destination)
    {
        try
        {
            _journal?.Record(new MoveRecord(DateTimeOffset.Now, operation, source, destination));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Could not write the move journal.", ex);
        }
    }

    private sealed record PendingElevated(int Index, string? Reference, bool WasHidden, bool AddSystem);
}
