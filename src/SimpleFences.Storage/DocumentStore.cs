using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using SimpleFences.Core.Widgets;

namespace SimpleFences.Storage;

/// <summary>Cached forecasts (one entry per rounded place) so the widget shows something offline and MET is not asked again too early.</summary>
public sealed class WeatherCacheFile
{
    public List<WeatherCacheEntry> Entries { get; set; } = [];
}

public sealed class WeatherCacheEntry
{
    /// <summary>Rounded coordinates, e.g. "21.03,105.85".</summary>
    public string Key { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string? LastModified { get; set; }

    public DateTimeOffset? Expires { get; set; }

    public DateTimeOffset FetchedAt { get; set; }
}

/// <summary>Result of loading a document; <see cref="Recovered"/> tells the user-facing code something was repaired.</summary>
public sealed record DocumentLoad<T>(T Value, bool Recovered);

/// <summary>
/// One JSON file of user data (notes, reminders…). Saved atomically with the previous version kept as
/// <c>.bak</c>; a file that cannot be read is moved aside (never overwritten) and the backup is used instead.
/// </summary>
public sealed class DocumentStore<T>
    where T : class, new()
{
    private readonly JsonTypeInfo<T> _info;

    public DocumentStore(string path, JsonTypeInfo<T> info)
    {
        Path = System.IO.Path.GetFullPath(path);
        _info = info;
    }

    public string Path { get; }

    public string BackupPath => Path + ".bak";

    public DocumentLoad<T> Load()
    {
        if (!File.Exists(Path))
        {
            return new(new T(), false);
        }

        if (TryRead(Path) is { } value)
        {
            return new(value, false);
        }

        Quarantine();
        return new(File.Exists(BackupPath) && TryRead(BackupPath) is { } backup ? backup : new T(), true);
    }

    public void Save(T value) => AtomicFile.WriteAllText(Path, Serialize(value), BackupPath);

    public string Serialize(T value) => JsonSerializer.Serialize(value, _info);

    /// <exception cref="JsonException">Not a valid document.</exception>
    public T Deserialize(string json) => JsonSerializer.Deserialize(json, _info) ?? throw new JsonException("Empty document.");

    private T? TryRead(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 20 * 1024 * 1024)
            {
                return null;
            }

            return JsonSerializer.Deserialize(File.ReadAllText(path), _info);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private void Quarantine()
    {
        try
        {
            File.Move(Path, $"{Path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leave it where it is; it is not overwritten until the next successful save.
        }
    }
}

/// <summary>Where the widget data lives (next to config.json).</summary>
public static class WidgetDataFiles
{
    public const string NotesEntry = "notes.json";
    public const string RemindersEntry = "reminders.json";
    public const string CalendarEntry = "calendar.json";

    public static DocumentStore<Core.Calendar.CalendarDocument> Calendar(AppPaths paths) =>
        new(System.IO.Path.Combine(paths.DataDirectory, CalendarEntry), StorageJsonContext.Default.CalendarDocument);

    public static DocumentStore<NotesDocument> Notes(AppPaths paths) =>
        new(System.IO.Path.Combine(paths.DataDirectory, NotesEntry), StorageJsonContext.Default.NotesDocument);

    public static DocumentStore<RemindersDocument> Reminders(AppPaths paths) =>
        new(System.IO.Path.Combine(paths.DataDirectory, RemindersEntry), StorageJsonContext.Default.RemindersDocument);

    public static DocumentStore<WeatherCacheFile> WeatherCache(AppPaths paths) =>
        new(System.IO.Path.Combine(paths.DataDirectory, "weather-cache.json"), StorageJsonContext.Default.WeatherCacheFile);

    public static DocumentStore<Core.Automation.SuggestionLog> Suggestions(AppPaths paths) =>
        new(System.IO.Path.Combine(paths.DataDirectory, "suggestions.json"), StorageJsonContext.Default.SuggestionLog);
}
