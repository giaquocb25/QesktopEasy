using SimpleFences.Core.Geometry;
using SimpleFences.Core.Items;

namespace SimpleFences.Core.Models;

/// <summary>
/// Repairs a configuration read from disk (or imported) so the rest of the app can trust it.
/// Every repair is reported so it can be logged.
/// </summary>
public static class ConfigValidator
{
    public const int MinBoxWidth = 96;
    public const int MinBoxHeight = 32;
    public const int MaxBoxDimension = 20000;
    public const int MaxNameLength = 100;

    public static IReadOnlyList<string> Normalize(AppConfig config)
    {
        var fixes = new List<string>();
        config.SchemaVersion = AppConfig.CurrentSchemaVersion;

        config.Settings ??= Fix(fixes, new GlobalSettings(), "settings missing");
        NormalizeSettings(config.Settings, fixes);

        if (config.DefaultStyle is null)
        {
            config.DefaultStyle = BoxStyle.CreateDefault(ThemeKind.Dark);
            fixes.Add("default style missing");
        }
        else if (config.DefaultStyle.Normalize())
        {
            fixes.Add("default style values clamped");
        }

        config.Boxes ??= Fix(fixes, new List<BoxModel>(), "box list missing");
        config.Boxes.RemoveAll(b => b is null);

        config.HiddenItems ??= [];
        int removedHidden = config.HiddenItems.RemoveAll(h =>
            h is null || string.IsNullOrWhiteSpace(h.ReferencePath) || string.IsNullOrWhiteSpace(h.OriginalPath));
        var seenReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        removedHidden += config.HiddenItems.RemoveAll(h => !seenReferences.Add(h.ReferencePath));
        if (removedHidden > 0)
        {
            fixes.Add($"{removedHidden} invalid or duplicated hidden-item records removed");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var box in config.Boxes)
        {
            if (!IsValidId(box.Id) || !ids.Add(box.Id))
            {
                string old = box.Id;
                do
                {
                    box.Id = BoxModel.NewId();
                }
                while (!ids.Add(box.Id));
                fixes.Add($"box id '{old}' invalid or duplicated → {box.Id}");
            }

            if (!IsSafeFolderName(box.FolderName) || !folders.Add(box.FolderName))
            {
                string old = box.FolderName;
                box.FolderName = BoxModel.FolderNameFor(box.Id);
                if (!folders.Add(box.FolderName))
                {
                    box.Id = BoxModel.NewId();
                    box.FolderName = BoxModel.FolderNameFor(box.Id);
                    folders.Add(box.FolderName);
                }

                fixes.Add($"box folder '{old}' invalid or shared → {box.FolderName}");
            }

            string name = (box.Name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                name = "Box";
            }

            if (name.Length > MaxNameLength)
            {
                name = name[..MaxNameLength];
            }

            if (name != box.Name)
            {
                box.Name = name;
                fixes.Add($"box {box.Id} name repaired");
            }

            var b = box.Bounds;
            var fixedBounds = new PixelRect(
                b.X, b.Y,
                Math.Clamp(b.Width, MinBoxWidth, MaxBoxDimension),
                Math.Clamp(b.Height, MinBoxHeight, MaxBoxDimension));
            if (fixedBounds != b)
            {
                box.Bounds = fixedBounds;
                fixes.Add($"box {box.Id} size clamped");
            }

            if (box.StyleOverride?.Normalize() == true)
            {
                fixes.Add($"box {box.Id} style values clamped");
            }

            if (box.Sort is not null && !Enum.IsDefined(box.Sort.Field))
            {
                box.Sort = null;
                fixes.Add($"box {box.Id} sort reset");
            }

            if (box.Category is { } category && !Enum.IsDefined(category))
            {
                box.Category = null;
                fixes.Add($"box {box.Id} category reset");
            }

            if (box.ItemOrder is { } order)
            {
                var clean = ManualOrder.Sanitize(order);
                if (clean.Count != order.Count)
                {
                    fixes.Add($"box {box.Id} item order cleaned");
                }

                box.ItemOrder = clean;
            }
        }

        NormalizeWidgets(config, fixes);
        return fixes;
    }

    private static void NormalizeWidgets(AppConfig config, List<string> fixes)
    {
        config.Widgets ??= Fix(fixes, new List<Widgets.WidgetModel>(), "widget list missing");
        int removed = config.Widgets.RemoveAll(w => w is null || !Enum.IsDefined(w.Kind));
        if (removed > 0)
        {
            fixes.Add($"{removed} unknown widgets removed");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var widget in config.Widgets)
        {
            if (!IsValidId(widget.Id) || !ids.Add(widget.Id))
            {
                do
                {
                    widget.Id = Widgets.WidgetModel.NewId();
                }
                while (!ids.Add(widget.Id));
                fixes.Add($"widget id repaired → {widget.Id}");
            }

            var (minWidth, minHeight) = Widgets.WidgetModel.MinimumSize(widget.Kind);
            var b = widget.Bounds;
            var clamped = new PixelRect(b.X, b.Y, Math.Clamp(b.Width, minWidth / 2, MaxBoxDimension), Math.Clamp(b.Height, minHeight / 2, MaxBoxDimension));
            if (clamped != b)
            {
                widget.Bounds = clamped;
                fixes.Add($"widget {widget.Id} size clamped");
            }

            if (widget.Place is { } place && !place.IsValid())
            {
                widget.Place = null;
                fixes.Add($"widget {widget.Id} place removed");
            }

            if (!Enum.IsDefined(widget.Unit))
            {
                widget.Unit = Widgets.TemperatureUnit.Celsius;
                fixes.Add($"widget {widget.Id} unit reset");
            }

            if (widget.Kind == Widgets.WidgetKind.Note && !IsValidId(widget.NoteId))
            {
                widget.NoteId = Widgets.WidgetModel.NewId();
                fixes.Add($"widget {widget.Id} note id repaired");
            }
        }
    }

    public static bool IsValidId(string? id) =>
        id is { Length: >= 4 and <= 32 } && id.All(char.IsAsciiHexDigit);

    /// <summary>A single path segment that cannot escape the storage root.</summary>
    public static bool IsSafeFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || name is "." or "..")
        {
            return false;
        }

        if (name.EndsWith('.') || name.EndsWith(' ') || name.StartsWith(' '))
        {
            return false;
        }

        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0;
    }

    private static void NormalizeCapture(GlobalSettings s, List<string> fixes)
    {
        if (!Enum.IsDefined(s.ScreenshotFormat))
        {
            s.ScreenshotFormat = Capture.ScreenshotFormat.Png;
            fixes.Add("screenshot format reset");
        }

        if (Capture.CaptureMath.NormalizeLimit(s.RecordingLimitSeconds) != s.RecordingLimitSeconds)
        {
            s.RecordingLimitSeconds = Capture.CaptureMath.NormalizeLimit(s.RecordingLimitSeconds);
            fixes.Add("recording limit reset");
        }

        if (Capture.CaptureMath.NormalizeFrameRate(s.RecordingFrameRate) != s.RecordingFrameRate)
        {
            s.RecordingFrameRate = Capture.CaptureMath.NormalizeFrameRate(s.RecordingFrameRate);
            fixes.Add("recording frame rate reset");
        }

        // A folder must be a full path; anything else falls back to Pictures / Videos.
        static bool Usable(string? folder) =>
            string.IsNullOrEmpty(folder) || (folder.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathFullyQualified(folder));

        if (!Usable(s.ScreenshotFolder))
        {
            s.ScreenshotFolder = string.Empty;
            fixes.Add("screenshot folder reset");
        }

        if (!Usable(s.VideoFolder))
        {
            s.VideoFolder = string.Empty;
            fixes.Add("video folder reset");
        }

        s.ScreenshotFolder ??= string.Empty;
        s.VideoFolder ??= string.Empty;
    }

    private static void NormalizeSettings(GlobalSettings s, List<string> fixes)
    {
        int Clamp(int value, int min, int max, string what)
        {
            int clamped = Math.Clamp(value, min, max);
            if (clamped != value)
            {
                fixes.Add($"setting {what} clamped");
            }

            return clamped;
        }

        s.GridSize = Clamp(s.GridSize, 4, 64, nameof(s.GridSize));
        s.SnapDistance = Clamp(s.SnapDistance, 0, 48, nameof(s.SnapDistance));
        s.ConfirmBulkThreshold = Clamp(s.ConfirmBulkThreshold, 1, 1000, nameof(s.ConfirmBulkThreshold));
        s.MaxAutoSnapshots = Clamp(s.MaxAutoSnapshots, 1, 100, nameof(s.MaxAutoSnapshots));
        s.DefaultReminderLeadMinutes = Clamp(s.DefaultReminderLeadMinutes, 0, Widgets.ReminderModel.MaxLeadMinutes, nameof(s.DefaultReminderLeadMinutes));
        if (!Enum.IsDefined(s.CalendarFaith))
        {
            s.CalendarFaith = Calendar.Faith.General;
            fixes.Add("calendar faith reset");
        }

        if (!Enum.IsDefined(s.Theme))
        {
            s.Theme = ThemePreference.Dark;
            fixes.Add("theme reset");
        }

        if (!Enum.IsDefined(s.TitleDoubleClick))
        {
            s.TitleDoubleClick = TitleDoubleClickAction.Collapse;
            fixes.Add("title double-click action reset");
        }

        if (!Enum.IsDefined(s.DesktopDropAction))
        {
            s.DesktopDropAction = DesktopDropAction.Move;
            fixes.Add("desktop drop action reset");
        }

        s.DefaultSort ??= new SortSpec();
        if (!Enum.IsDefined(s.DefaultSort.Field) || s.DefaultSort.Field == SortField.Manual)
        {
            s.DefaultSort = new SortSpec();
            fixes.Add("default sort reset");
        }

        s.Graphics ??= new Graphics.GraphicsOptions();
        if (!Enum.IsDefined(s.Graphics.Preset))
        {
            s.Graphics.Preset = Graphics.GraphicsPreset.Medium;
            fixes.Add("graphics preset reset");
        }

        if (s.WeatherPlace is { } place && !place.IsValid())
        {
            s.WeatherPlace = null;
            fixes.Add("weather place removed");
        }

        if (!Enum.IsDefined(s.TemperatureUnit))
        {
            s.TemperatureUnit = Widgets.TemperatureUnit.Celsius;
            fixes.Add("temperature unit reset");
        }

        if (!Enum.IsDefined(s.LaptopMode))
        {
            s.LaptopMode = LaptopMode.Auto;
            fixes.Add("laptop mode reset");
        }

        NormalizeCapture(s, fixes);

        s.Profiles ??= [];
        int removedProfiles = s.Profiles.RemoveAll(p => p is null);
        var profileIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in s.Profiles)
        {
            if (!IsValidId(profile.Id) || !profileIds.Add(profile.Id))
            {
                profile.Id = BoxModel.NewId();
                profileIds.Add(profile.Id);
                fixes.Add("profile id repaired");
            }

            profile.Name = (profile.Name ?? string.Empty).Trim();
            if (profile.Name.Length == 0 || profile.Name.Length > Automation.ProfileModel.MaxNameLength)
            {
                profile.Name = profile.Name.Length == 0 ? "Profile" : profile.Name[..Automation.ProfileModel.MaxNameLength];
                fixes.Add("profile name repaired");
            }

            if (!Enum.IsDefined(profile.Kind))
            {
                profile.Kind = Automation.ProfileKind.Custom;
            }

            profile.Boxes ??= [];
            profile.Widgets ??= [];
            removedProfiles += profile.Boxes.Count(p => p.Value is null) + profile.Widgets.Count(p => p.Value is null);
            foreach (var key in profile.Boxes.Where(p => p.Value is null).Select(p => p.Key).ToList())
            {
                profile.Boxes.Remove(key);
            }

            foreach (var key in profile.Widgets.Where(p => p.Value is null).Select(p => p.Key).ToList())
            {
                profile.Widgets.Remove(key);
            }
        }

        if (removedProfiles > 0)
        {
            fixes.Add("invalid profile entries removed");
        }

        if (s.ActiveProfileId is { } active && s.Profiles.All(p => p.Id != active))
        {
            s.ActiveProfileId = s.Profiles.FirstOrDefault()?.Id;
            fixes.Add("active profile reset");
        }

        foreach (string action in ShortcutActions.All)
        {
            var hotkey = ShortcutActions.Get(s, action);
            if (hotkey is null || (!string.IsNullOrEmpty(hotkey.Key) && !hotkey.IsValid()))
            {
                ShortcutActions.Set(s, action, ShortcutActions.Default(action));
                fixes.Add(action == ShortcutActions.ToggleBoxes ? "hotkey reset" : $"hotkey {action} reset");
            }
        }

        // Two actions on one combination would both fail: the first keeps it, a later one gets its default
        // (or is turned off when that is taken too).
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (string action in ShortcutActions.All)
        {
            var hotkey = ShortcutActions.Get(s, action);
            if (string.IsNullOrEmpty(hotkey.Key) || taken.Add(hotkey.ToString()))
            {
                continue;
            }

            var fallback = ShortcutActions.Default(action);
            bool fallbackFree = taken.Add(fallback.ToString());
            ShortcutActions.Set(s, action, fallbackFree ? fallback : new HotkeySetting { Control = false, Alt = false, Key = string.Empty });
            fixes.Add($"hotkey {action} duplicate {(fallbackFree ? "reset" : "turned off")}");
        }

        if (!IsSafeFolderName(s.StorageFolderName))
        {
            s.StorageFolderName = GlobalSettings.DefaultStorageFolderName;
            fixes.Add("storage folder name reset");
        }

        if (!GlobalSettings.SupportedLanguages.Contains(s.Language))
        {
            s.Language = GlobalSettings.SupportedLanguages[0];
            fixes.Add("language reset");
        }
    }

    private static T Fix<T>(List<string> fixes, T value, string message)
    {
        fixes.Add(message);
        return value;
    }
}
