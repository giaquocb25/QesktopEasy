namespace SimpleFences.Core.Conversion;

/// <summary>
/// One page of the result: page <see cref="Page"/> (1-based) of input file <see cref="File"/> (index in the input list),
/// turned clockwise by <see cref="Rotation"/> degrees on top of its own rotation. Images are files with one page.
/// </summary>
public readonly record struct PlannedPage(int File, int Page, int Rotation = 0)
{
    public static int Normalize(int degrees) => ((degrees % 360) + 360) % 360;
}

/// <summary>
/// The pages as the user arranged them in the page editor: order, rotation, and where to cut when splitting.
/// <see cref="CutsAfter"/> holds positions in <see cref="Pages"/> (0-based) after which a new file starts.
/// </summary>
public sealed record PagePlan(IReadOnlyList<PlannedPage> Pages, IReadOnlyCollection<int>? CutsAfter = null)
{
    /// <summary>Consecutive groups of pages, one per output file (no cut = every page on its own).</summary>
    public IReadOnlyList<IReadOnlyList<PlannedPage>> Groups()
    {
        if (CutsAfter is not { Count: > 0 } cuts)
        {
            return Pages.Select(p => (IReadOnlyList<PlannedPage>)[p]).ToList();
        }

        var groups = new List<IReadOnlyList<PlannedPage>>();
        var current = new List<PlannedPage>();
        for (int i = 0; i < Pages.Count; i++)
        {
            current.Add(Pages[i]);
            if (cuts.Contains(i) || i == Pages.Count - 1)
            {
                groups.Add(current);
                current = [];
            }
        }

        return groups;
    }

    /// <summary>"1-3, 5, 8" for a list of page numbers (shown next to the page editor, accepted back by <see cref="PageRanges"/>).</summary>
    public static string Describe(IEnumerable<int> pages)
    {
        var list = pages.ToList();
        var parts = new List<string>();
        for (int i = 0; i < list.Count;)
        {
            int j = i;
            while (j + 1 < list.Count && list[j + 1] == list[j] + 1)
            {
                j++;
            }

            parts.Add(j - i >= 2 ? $"{list[i]}-{list[j]}" : j == i ? $"{list[i]}" : $"{list[i]}, {list[j]}");
            i = j + 1;
        }

        return string.Join(", ", parts);
    }
}
