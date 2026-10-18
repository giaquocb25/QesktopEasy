using SimpleFences.Core.Weather;

namespace SimpleFences.Core.Automation;

/// <summary>Something the Quick Launcher can open: an item in a box, on the Desktop or in the Start menu.</summary>
public sealed record LauncherEntry(string Name, string Path, string Source);

/// <summary>
/// Ranking for the Quick Launcher, done on the PC. Accents and case are ignored ("bao cao" finds "Báo cáo"),
/// a name that starts with the text beats one that only contains it, and initials work ("vsc" → "Visual Studio Code").
/// </summary>
public static class LauncherSearch
{
    public static IReadOnlyList<LauncherEntry> Rank(string? query, IEnumerable<LauncherEntry> entries, int max = 8)
    {
        string q = WeatherPlaces.Normalize(query ?? string.Empty);
        if (q.Length == 0)
        {
            return [];
        }

        return entries
            .Select(e => (Entry: e, Score: Score(q, WeatherPlaces.Normalize(System.IO.Path.GetFileNameWithoutExtension(e.Name)))))
            .Where(x => x.Score > 0)
            .GroupBy(x => x.Entry.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => x.Score).First())
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.Name.Length)
            .ThenBy(x => x.Entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max)
            .Select(x => x.Entry)
            .ToList();
    }

    /// <summary>0 = no match. Higher is better.</summary>
    public static int Score(string query, string name)
    {
        if (name.Length == 0)
        {
            return 0;
        }

        if (name == query)
        {
            return 1000;
        }

        if (name.StartsWith(query, StringComparison.Ordinal))
        {
            return 800;
        }

        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var queryWords = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (queryWords.All(q => words.Any(w => w.StartsWith(q, StringComparison.Ordinal))))
        {
            return 600;
        }

        if (name.Contains(query, StringComparison.Ordinal))
        {
            return 400;
        }

        string initials = string.Concat(words.Select(w => w[0]));
        if (query.Length >= 2 && !query.Contains(' ') && initials.StartsWith(query, StringComparison.Ordinal))
        {
            return 300;
        }

        return 0;
    }
}
