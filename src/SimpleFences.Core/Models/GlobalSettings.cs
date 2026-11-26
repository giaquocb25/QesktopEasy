namespace SimpleFences.Core.Models;

public enum TitleDoubleClickAction
{
    Collapse,
    Rename,
    None,
}

public enum DesktopDropAction
{
    /// <summary>Move the Desktop item into the box folder (it leaves the Desktop).</summary>
    Move,

    /// <summary>Leave the item on the Desktop and put a shortcut in the box.</summary>
    Shortcut,
}

public enum SortField
{
    Name,
    Type,
    DateModified,

    /// <summary>The user's own order (dragged within the box), kept in <see cref="BoxModel.ItemOrder"/>. Per box only.</summary>
    Manual,
}

public sealed class SortSpec
{
    public SortSpec()
    {
    }

    public SortSpec(SortField field, bool descending)
    {
        Field = field;
        Descending = descending;
    }

    public SortField Field { get; set; } = SortField.Name;

    public bool Descending { get; set; }

    public SortSpec Clone() => new(Field, Descending);
}

public sealed class HotkeySetting
{
    public bool Control { get; set; } = true;

    public bool Alt { get; set; } = true;

    public bool Shift { get; set; }

    public bool Windows { get; set; }

    /// <summary>Key name: "A".."Z", "0".."9", "F1".."F12", or empty for no hotkey.</summary>
    public string Key { get; set; } = "D";

    public HotkeySetting Clone() => (HotkeySetting)MemberwiseClone();

    public bool IsValid() => IsValidKey(Key) && (Control || Alt || Shift || Windows);

    public static bool IsValidKey(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (key.Length == 1)
        {
            return char.IsAsciiLetterUpper(key[0]) || char.IsAsciiDigit(key[0]);
        }

        if (key == "Space")
        {
            return true;
        }

        return key[0] == 'F' && int.TryParse(key.AsSpan(1), out int n) && n is >= 1 and <= 12;
    }

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Control)
        {
            parts.Add("Ctrl");
        }

        if (Alt)
        {
            parts.Add("Alt");
        }

        if (Shift)
        {
            parts.Add("Shift");
        }

        if (Windows)
        {
            parts.Add("Win");
        }

        parts.Add(Key);
        return string.Join('+', parts);
    }
}

/// <summary>Laptop mode: fewer effects and fewer background updates to save battery.</summary>
public enum LaptopMode
{
    /// <summary>On while the laptop runs on battery.</summary>
    Auto,
    Off,
    On,
}

/// <summary>Application-wide options, grouped like the Settings window.</summary>
public sealed class GlobalSettings
{
    public const string DefaultStorageFolderName = "Qesktop Easy";

    /// <summary>UI languages with a translation; the first one is the default.</summary>
    public static readonly IReadOnlyList<string> SupportedLanguages = ["vi", "en"];

    // ---- Appearance --------------------------------------------------------------------
    public ThemePreference Theme { get; set; } = ThemePreference.Dark;

    public bool ShowShortcutArrows { get; set; } = true;

    public bool ShowThumbnails { get; set; } = true;

    /// <summary>Low / Medium / High effects and the "reduce" options.</summary>
    public Graphics.GraphicsOptions Graphics { get; set; } = new();

    // ---- Behavior ----------------------------------------------------------------------
    public bool OpenWithSingleClick { get; set; }

    public TitleDoubleClickAction TitleDoubleClick { get; set; } = TitleDoubleClickAction.Collapse;

    public bool ExpandCollapsedOnHover { get; set; } = true;

    public HotkeySetting ToggleHotkey { get; set; } = new();

    /// <summary>Opens the Quick Actions panel (default Ctrl+Alt+Q).</summary>
    public HotkeySetting QuickActionsHotkey { get; set; } = ShortcutActions.Default(ShortcutActions.QuickActions);

    /// <summary>Opens the Quick Launcher (default Ctrl+Alt+Space).</summary>
    public HotkeySetting LauncherHotkey { get; set; } = ShortcutActions.Default(ShortcutActions.Launcher);

    /// <summary>Opens the file converter (default Ctrl+Alt+C).</summary>
    public HotkeySetting ConverterHotkey { get; set; } = ShortcutActions.Default(ShortcutActions.Converter);

    /// <summary>Turns Focus mode on/off (off by default; set in Settings → Shortcuts).</summary>
    public HotkeySetting FocusHotkey { get; set; } = ShortcutActions.Default(ShortcutActions.Focus);

    public DesktopDropAction DesktopDropAction { get; set; } = DesktopDropAction.Move;

    /// <summary>
    /// When on, Desktop items put into a box stay where they are (same path) and are only hidden on the
    /// Desktop; the box gets a shortcut to them. Takes precedence over <see cref="DesktopDropAction"/>.
    /// </summary>
    public bool HideOnDesktop { get; set; }

    /// <summary>
    /// With <see cref="HideOnDesktop"/>: also set the System attribute, so hidden icons stay hidden even when
    /// Explorer shows hidden items (they only reappear if "Hide protected operating system files" is turned off).
    /// </summary>
    public bool SuperHide { get; set; } = true;

    /// <summary>
    /// With <see cref="HideOnDesktop"/>: also hide Public Desktop items (shared by all accounts). Each
    /// operation asks for administrator approval once.
    /// </summary>
    public bool HidePublicItems { get; set; }

    /// <summary>Ask for confirmation before moving at least this many items in one operation.</summary>
    public int ConfirmBulkThreshold { get; set; } = 10;

    public bool DesktopContextMenu { get; set; } = true;

    // ---- Calendar and reminders --------------------------------------------------------------

    /// <summary>Which calendar to show: solar only and Catholic/Protestant feasts, or solar + lunar and Buddhist… days.</summary>
    public Core.Calendar.Faith CalendarFaith { get; set; } = Core.Calendar.Faith.General;

    /// <summary>Announce major holidays and marked days once on the day (tray notification).</summary>
    public bool CalendarAnnouncements { get; set; } = true;

    /// <summary>How many minutes before an appointment a new reminder goes off by default.</summary>
    public int DefaultReminderLeadMinutes { get; set; } = 15;

    /// <summary>
    /// Pins the box folder to Quick Access, so files kept in boxes can be picked in every Open/Save dialog (web
    /// uploads included) although the folder is hidden on the Desktop.
    /// </summary>
    public bool ShowBoxesInFileDialogs { get; set; } = true;

    /// <summary>
    /// The folder this app pinned to Quick Access. Lets the app pin once and not again after the user unpinned it
    /// by hand (only turning the setting off and on pins again).
    /// </summary>
    public string? QuickAccessPinnedPath { get; set; }

    public bool BoxesVisible { get; set; } = true;

    // ---- Layout ------------------------------------------------------------------------
    public bool SnapToGrid { get; set; } = true;

    /// <summary>Grid size in DIPs (scaled by monitor DPI when used).</summary>
    public int GridSize { get; set; } = 8;

    public bool SnapToEdges { get; set; } = true;

    /// <summary>Edge snapping distance in DIPs.</summary>
    public int SnapDistance { get; set; } = 12;

    public SortSpec DefaultSort { get; set; } = new();

    // ---- Startup & Backup --------------------------------------------------------------
    public bool StartWithWindows { get; set; } = true;

    public bool AutoSnapshotDaily { get; set; } = true;

    public int MaxAutoSnapshots { get; set; } = 10;

    /// <summary>Folder (inside the user's Desktop) that holds the box folders.</summary>
    public string StorageFolderName { get; set; } = DefaultStorageFolderName;

    public string Language { get; set; } = "vi";

    public bool FirstRunCompleted { get; set; }

    /// <summary>The Settings window also lists the advanced pages (Performance, Desktop integration…).</summary>
    public bool ShowAdvancedSettings { get; set; }

    // ---- Widgets -----------------------------------------------------------------------

    /// <summary>Place for weather widgets. None until the user chooses one: nothing is requested before that.</summary>
    public Widgets.WeatherPlace? WeatherPlace { get; set; }

    public Widgets.TemperatureUnit TemperatureUnit { get; set; } = Widgets.TemperatureUnit.Celsius;

    // ---- Automation --------------------------------------------------------------------

    /// <summary>Offer once to put a new Desktop item into the matching box.</summary>
    public bool SmartSuggestions { get; set; } = true;

    public LaptopMode LaptopMode { get; set; } = LaptopMode.Auto;

    /// <summary>Saved arrangements (Work, Study, Personal, own ones). Empty until profiles are first used.</summary>
    public List<Automation.ProfileModel> Profiles { get; set; } = [];

    public string? ActiveProfileId { get; set; }

    // ---- Screenshot and screen recording -------------------------------------------------

    /// <summary>Folder for screenshots; empty = Pictures\Qesktop Easy.</summary>
    public string ScreenshotFolder { get; set; } = string.Empty;

    /// <summary>Folder for recordings; empty = Videos\Qesktop Easy.</summary>
    public string VideoFolder { get; set; } = string.Empty;

    public Capture.ScreenshotFormat ScreenshotFormat { get; set; } = Capture.ScreenshotFormat.Png;

    public bool ScreenshotToClipboard { get; set; } = true;

    /// <summary>File names with the date and time ("Ảnh chụp 2026-10-18 14.05.33"); otherwise numbered.</summary>
    public bool TimestampFileNames { get; set; } = true;

    /// <summary>One of <see cref="Capture.CaptureMath.RecordingLimits"/> (30 s, 1, 2 or 3 minutes).</summary>
    public int RecordingLimitSeconds { get; set; } = 60;

    public bool RecordCursor { get; set; } = true;

    /// <summary>15 or 30 frames per second (experimental setting; 15 is lighter on old PCs).</summary>
    public int RecordingFrameRate { get; set; } = 30;

    /// <summary>Use the graphics card's video encoder when Windows offers one (experimental setting).</summary>
    public bool HardwareVideoEncoding { get; set; } = true;

    public HotkeySetting ScreenshotHotkey { get; set; } = ShortcutActions.Default(ShortcutActions.Screenshot);

    public HotkeySetting RecordHotkey { get; set; } = ShortcutActions.Default(ShortcutActions.ScreenRecord);

    // ---- Updates -------------------------------------------------------------------------

    /// <summary>Look for a new version on GitHub every 2 weeks (only the version number is downloaded until the user agrees).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Last successful check (the next one is due 14 days later).</summary>
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>A version the user chose to skip: it is not offered again (a later one is).</summary>
    public string? SkippedUpdateVersion { get; set; }

    public DateTimeOffset? LastAutoSnapshot { get; set; }

    public GlobalSettings Clone()
    {
        var copy = (GlobalSettings)MemberwiseClone();
        copy.ToggleHotkey = ToggleHotkey.Clone();
        copy.QuickActionsHotkey = QuickActionsHotkey.Clone();
        copy.LauncherHotkey = LauncherHotkey.Clone();
        copy.ConverterHotkey = ConverterHotkey.Clone();
        copy.FocusHotkey = FocusHotkey.Clone();
        copy.ScreenshotHotkey = ScreenshotHotkey.Clone();
        copy.RecordHotkey = RecordHotkey.Clone();
        copy.DefaultSort = DefaultSort.Clone();
        copy.Graphics = Graphics.Clone();
        copy.Profiles = Profiles.Select(p => p.Clone()).ToList();
        return copy;
    }
}
