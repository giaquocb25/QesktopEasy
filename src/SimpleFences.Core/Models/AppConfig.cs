namespace SimpleFences.Core.Models;

/// <summary>Everything SimpleFences persists in config.json.</summary>
public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public GlobalSettings Settings { get; set; } = new();

    public BoxStyle DefaultStyle { get; set; } = BoxStyle.CreateDefault(ThemeKind.Dark);

    public List<BoxModel> Boxes { get; set; } = [];

    /// <summary>
    /// Desktop items hidden by SimpleFences ("hide on Desktop" mode). This reflects the file system, so
    /// restoring a snapshot or importing a configuration never replaces it.
    /// </summary>
    public List<HiddenDesktopItem> HiddenItems { get; set; } = [];

    /// <summary>Clock, weather, note and reminder widgets (their notes and reminders live in their own files).</summary>
    public List<Widgets.WidgetModel> Widgets { get; set; } = [];

    /// <summary>What the last Desktop clean-up did, so it can be undone (also after a restart).</summary>
    public CleanupRecord? LastCleanup { get; set; }

    public AppConfig Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        Settings = Settings.Clone(),
        DefaultStyle = DefaultStyle.Clone(),
        Boxes = Boxes.Select(b => b.Clone()).ToList(),
        HiddenItems = HiddenItems.Select(h => h.Clone()).ToList(),
        Widgets = Widgets.Select(w => w.Clone()).ToList(),
        LastCleanup = LastCleanup is null ? null : new CleanupRecord { At = LastCleanup.At, ReferencePaths = [.. LastCleanup.ReferencePaths], CreatedBoxIds = [.. LastCleanup.CreatedBoxIds] },
    };

    public BoxStyle ResolveStyle(BoxModel box) => box.StyleOverride ?? DefaultStyle;

    public SortSpec ResolveSort(BoxModel box) => box.Sort ?? Settings.DefaultSort;
}

/// <summary>A Desktop clean-up: the shortcuts it put into boxes (their originals were only hidden) and the boxes it made.</summary>
public sealed class CleanupRecord
{
    public DateTimeOffset At { get; set; }

    public List<string> ReferencePaths { get; set; } = [];

    public List<string> CreatedBoxIds { get; set; } = [];
}
