using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Models;

namespace SimpleFences.Storage;

/// <summary>Source-generated JSON metadata: no reflection at startup, enums written as names.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(SnapshotFile))]
[JsonSerializable(typeof(MoveRecord))]
[JsonSerializable(typeof(Core.Widgets.NotesDocument))]
[JsonSerializable(typeof(Core.Widgets.RemindersDocument))]
[JsonSerializable(typeof(Core.Calendar.CalendarDocument))]
[JsonSerializable(typeof(WeatherCacheFile))]
[JsonSerializable(typeof(Core.Automation.SuggestionLog))]
internal sealed partial class StorageJsonContext : JsonSerializerContext
{
}

/// <summary>A saved layout. The file is self-describing so it can be listed without the app state.</summary>
public sealed class SnapshotFile
{
    public int SchemaVersion { get; set; } = AppConfig.CurrentSchemaVersion;

    public string Name { get; set; } = string.Empty;

    public SnapshotKind Kind { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public AppConfig Config { get; set; } = new();
}

public enum SnapshotKind
{
    Manual,
    Automatic,
    BeforeRestore,
    BeforeImport,
}
