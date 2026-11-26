namespace SimpleFences.Core.Conversion;

/// <summary>
/// Page lists typed by people: "1-3, 5, 8-" (8 to the end), "-4" (1 to 4), "3,1,2" (that order). Pages are 1-based.
/// Groups are separated by commas or semicolons; a split tool makes one file per group.
/// </summary>
public static class PageRanges
{
    /// <summary>Pages in the order written (duplicates kept: "1,1" prints page 1 twice). Empty text = every page.</summary>
    public static IReadOnlyList<int> Parse(string? text, int pageCount) =>
        ParseGroups(text, pageCount).SelectMany(g => g).ToList();

    /// <summary>Each comma-separated part as its own list of pages. Empty text = one group with every page.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> ParseGroups(string? text, int pageCount)
    {
        if (pageCount <= 0)
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return [Enumerable.Range(1, pageCount).ToList()];
        }

        var groups = new List<IReadOnlyList<int>>();
        foreach (string raw in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string part = raw.Replace('–', '-').Replace('—', '-').Replace(" ", string.Empty, StringComparison.Ordinal);
            int dash = part.IndexOf('-');
            int from, to;
            if (dash < 0)
            {
                from = to = ParseNumber(part, raw);
            }
            else
            {
                string left = part[..dash], right = part[(dash + 1)..];
                from = left.Length == 0 ? 1 : ParseNumber(left, raw);
                to = right.Length == 0 ? pageCount : ParseNumber(right, raw);
            }

            if (from < 1 || to < 1 || from > pageCount || to > pageCount)
            {
                throw new FormatException($"Page {Math.Max(from, to)} does not exist (the file has {pageCount}).");
            }

            groups.Add(from <= to ? Enumerable.Range(from, to - from + 1).ToList() : Enumerable.Range(to, from - to + 1).Reverse().ToList());
        }

        if (groups.Count == 0)
        {
            throw new FormatException("No pages given.");
        }

        return groups;
    }

    /// <summary>The pages not listed (for "delete pages"), in order.</summary>
    public static IReadOnlyList<int> Complement(string? text, int pageCount)
    {
        var remove = Parse(text, pageCount).ToHashSet();
        return Enumerable.Range(1, pageCount).Where(p => !remove.Contains(p)).ToList();
    }

    private static int ParseNumber(string text, string part) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n)
            ? n
            : throw new FormatException($"'{part}' is not a page number or range.");
}
