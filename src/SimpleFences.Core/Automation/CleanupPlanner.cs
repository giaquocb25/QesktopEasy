namespace SimpleFences.Core.Automation;

/// <summary>An item on the Desktop considered for clean-up.</summary>
public sealed record DesktopEntry(string Path, string Name, bool IsDirectory, string? ShortcutTarget = null);

/// <summary>An existing box and what it is for (set by the user, or guessed from its name).</summary>
public sealed record BoxTarget(string BoxId, string Name, ItemCategory? Category);

/// <summary>Items of one category and where they go: an existing box, or a new box for that category.</summary>
public sealed record CleanupGroup(ItemCategory Category, string? BoxId, IReadOnlyList<DesktopEntry> Items)
{
    public bool NeedsNewBox => BoxId is null;
}

/// <summary>
/// Groups Desktop items by category and picks a box for each group. Pure planning: nothing is moved here, the
/// user sees the plan first, and the clean-up itself keeps every file where it is (hidden + shortcut in the box).
/// </summary>
public static class CleanupPlanner
{
    public static IReadOnlyList<CleanupGroup> Plan(IEnumerable<DesktopEntry> desktop, IReadOnlyList<BoxTarget> boxes)
    {
        return desktop
            .Where(e => !ItemClassifier.IsIgnored(e.Name))
            .GroupBy(e => ItemClassifier.Classify(e.Name, e.IsDirectory, e.ShortcutTarget))
            .OrderBy(g => g.Key)
            .Select(g => new CleanupGroup(g.Key, FindBox(boxes, g.Key)?.BoxId, g.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .ToList();
    }

    /// <summary>The box for a category: one marked with it, else one whose name says so.</summary>
    public static BoxTarget? FindBox(IReadOnlyList<BoxTarget> boxes, ItemCategory category) =>
        boxes.FirstOrDefault(b => b.Category == category)
        ?? boxes.FirstOrDefault(b => b.Category is null && ItemClassifier.FromBoxName(b.Name) == category);
}
