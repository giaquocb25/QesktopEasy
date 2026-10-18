using SimpleFences.Core.Models;

namespace SimpleFences.Core.Items;

/// <summary>Box item ordering. Folders always come first, like Explorer, except in the user's own order.</summary>
public static class ItemSorter
{
    public static IReadOnlyList<BoxItem> Sort(
        IEnumerable<BoxItem> items, SortSpec spec, Func<BoxItem, string>? typeName = null, IComparer<string>? nameComparer = null,
        IReadOnlyList<string>? manualOrder = null)
    {
        nameComparer ??= NaturalStringComparer.Instance;
        typeName ??= static i => i.IsDirectory ? string.Empty : i.Extension.ToUpperInvariant();

        if (spec.Field == SortField.Manual)
        {
            // Items the order does not know yet (just added) go to the end, by name.
            var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < (manualOrder?.Count ?? 0); i++)
            {
                rank.TryAdd(manualOrder![i], i);
            }

            return items
                .OrderBy(i => rank.TryGetValue(i.FileName, out int r) ? r : int.MaxValue)
                .ThenBy(i => i.DefaultDisplayName, nameComparer)
                .ToList();
        }

        var ordered = items.OrderByDescending(i => i.IsDirectory);
        ordered = spec.Field switch
        {
            SortField.Type => (spec.Descending
                    ? ordered.ThenByDescending(typeName, StringComparer.CurrentCultureIgnoreCase)
                    : ordered.ThenBy(typeName, StringComparer.CurrentCultureIgnoreCase))
                .ThenBy(i => i.DefaultDisplayName, nameComparer),
            SortField.DateModified => (spec.Descending
                    ? ordered.ThenByDescending(i => i.LastWriteTimeUtc)
                    : ordered.ThenBy(i => i.LastWriteTimeUtc))
                .ThenBy(i => i.DefaultDisplayName, nameComparer),
            _ => spec.Descending
                ? ordered.ThenByDescending(i => i.DefaultDisplayName, nameComparer)
                : ordered.ThenBy(i => i.DefaultDisplayName, nameComparer),
        };

        return ordered.ToList();
    }
}
