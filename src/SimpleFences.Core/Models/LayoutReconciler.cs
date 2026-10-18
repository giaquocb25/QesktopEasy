namespace SimpleFences.Core.Models;

public sealed record ReconcileResult(List<BoxModel> Boxes, IReadOnlyList<BoxModel> KeptBecauseNotEmpty);

/// <summary>
/// Applies a layout from a snapshot or import without ever hiding files: a current box whose folder
/// still holds items but that is absent from the incoming layout is kept. Boxes are matched by folder.
/// </summary>
public static class LayoutReconciler
{
    public static ReconcileResult Apply(IReadOnlyList<BoxModel> current, IReadOnlyList<BoxModel> incoming, Func<BoxModel, bool> hasContent)
    {
        var result = incoming.Select(b => b.Clone()).ToList();
        var incomingFolders = new HashSet<string>(result.Select(b => b.FolderName), StringComparer.OrdinalIgnoreCase);
        var kept = new List<BoxModel>();

        foreach (var box in current)
        {
            if (incomingFolders.Contains(box.FolderName) || !hasContent(box))
            {
                continue;
            }

            var copy = box.Clone();
            result.Add(copy);
            kept.Add(copy);
        }

        return new ReconcileResult(result, kept);
    }
}
