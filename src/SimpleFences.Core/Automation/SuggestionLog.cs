namespace SimpleFences.Core.Automation;

/// <summary>
/// Desktop items already offered to a box (suggestions.json). Each item is offered at most once, whatever the
/// answer: the key is its path plus its creation time, so a different file later saved under the same name
/// counts as new. Only the most recent entries are kept.
/// </summary>
public sealed class SuggestionLog
{
    public const int MaxEntries = 2000;

    public List<string> Offered { get; set; } = [];

    public static string Key(string path, DateTime createdUtc) =>
        $"{Path.GetFullPath(path).ToUpperInvariant()}|{createdUtc.Ticks}";

    public bool WasOffered(string key) => Offered.Contains(key, StringComparer.Ordinal);

    public void Add(string key)
    {
        if (WasOffered(key))
        {
            return;
        }

        Offered.Add(key);
        if (Offered.Count > MaxEntries)
        {
            Offered.RemoveRange(0, Offered.Count - MaxEntries);
        }
    }
}
