namespace SimpleFences.Core.Models;

/// <summary>Actions that can have a global keyboard shortcut. The ids are stable (they are used in the UI and logs).</summary>
public static class ShortcutActions
{
    public const string ToggleBoxes = "toggle-boxes";
    public const string QuickActions = "quick-actions";
    public const string Launcher = "launcher";
    public const string Focus = "focus-mode";
    public const string Screenshot = "screenshot";
    public const string ScreenRecord = "screen-record";
    public const string Converter = "converter";

    public static IReadOnlyList<string> All { get; } = [ToggleBoxes, QuickActions, Launcher, Converter, Focus, Screenshot, ScreenRecord];

    public static HotkeySetting Get(GlobalSettings settings, string action) => action switch
    {
        ToggleBoxes => settings.ToggleHotkey,
        QuickActions => settings.QuickActionsHotkey,
        Launcher => settings.LauncherHotkey,
        Focus => settings.FocusHotkey,
        Screenshot => settings.ScreenshotHotkey,
        ScreenRecord => settings.RecordHotkey,
        Converter => settings.ConverterHotkey,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    public static void Set(GlobalSettings settings, string action, HotkeySetting hotkey)
    {
        switch (action)
        {
            case ToggleBoxes:
                settings.ToggleHotkey = hotkey;
                break;
            case QuickActions:
                settings.QuickActionsHotkey = hotkey;
                break;
            case Launcher:
                settings.LauncherHotkey = hotkey;
                break;
            case Focus:
                settings.FocusHotkey = hotkey;
                break;
            case Screenshot:
                settings.ScreenshotHotkey = hotkey;
                break;
            case ScreenRecord:
                settings.RecordHotkey = hotkey;
                break;
            case Converter:
                settings.ConverterHotkey = hotkey;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }

    public static HotkeySetting Default(string action) => action switch
    {
        ToggleBoxes => new HotkeySetting(),                    // Ctrl+Alt+D
        QuickActions => new HotkeySetting { Key = "Q" },      // Ctrl+Alt+Q
        Launcher => new HotkeySetting { Key = "Space" },      // Ctrl+Alt+Space
        Converter => new HotkeySetting { Key = "C" },          // Ctrl+Alt+C
        Focus or Screenshot or ScreenRecord => new HotkeySetting { Control = false, Alt = false, Key = string.Empty }, // off until the user picks one
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };
}

/// <summary>Why a key combination is a poor choice for a global shortcut.</summary>
public enum HotkeyConflict
{
    None,

    /// <summary>Used by Windows itself (Alt+F4, Shift+F10…): it would not work or would break Windows.</summary>
    Windows,

    /// <summary>Uses the Windows key: many of these are reserved now or in future Windows versions.</summary>
    WindowsKey,

    /// <summary>A shortcut every application uses (Ctrl+C, Ctrl+S…): taking it globally breaks them everywhere.</summary>
    CommonApplication,

    /// <summary>Two global shortcuts of this app are the same.</summary>
    Duplicate,
}

/// <summary>Static checks done before a shortcut is registered (Windows reports the remaining conflicts at registration).</summary>
public static class HotkeyConflicts
{
    private static readonly HashSet<string> WindowsReserved = new(StringComparer.Ordinal)
    {
        "Alt+F4", "Alt+F6", "Ctrl+Alt+F4", "Ctrl+F4", "Alt+F10", "Shift+F10", "Ctrl+Shift+F10", "Ctrl+Alt+F12",
    };

    /// <summary>The most important problem first: a duplicate cannot work at all, the others are warnings.</summary>
    public static HotkeyConflict Check(HotkeySetting hotkey, IEnumerable<HotkeySetting>? others = null)
    {
        if (string.IsNullOrEmpty(hotkey.Key))
        {
            return HotkeyConflict.None; // turned off
        }

        string text = hotkey.ToString();
        if (others is not null && others.Any(o => !string.IsNullOrEmpty(o.Key) && o.ToString() == text))
        {
            return HotkeyConflict.Duplicate;
        }

        bool space = hotkey.Key == "Space";
        bool functionKey = hotkey.Key.Length > 1 && !space;
        bool onlyAlt = hotkey.Alt && !hotkey.Control && !hotkey.Shift && !hotkey.Windows;
        if (WindowsReserved.Contains(text) || (onlyAlt && (functionKey || space)))
        {
            return HotkeyConflict.Windows; // Alt+Space opens every window's system menu
        }

        if (space && !hotkey.Windows && !(hotkey.Control && hotkey.Alt))
        {
            return HotkeyConflict.CommonApplication; // Ctrl+Space (input methods, code completion), Shift+Space
        }

        if (hotkey.Windows)
        {
            return HotkeyConflict.WindowsKey;
        }

        if (!hotkey.Control && !hotkey.Alt)
        {
            return HotkeyConflict.CommonApplication; // Shift + key types text or is taken by programs everywhere
        }

        if (!functionKey && hotkey.Control != hotkey.Alt)
        {
            return HotkeyConflict.CommonApplication; // Ctrl+letter (copy, save…) or Alt+letter (menus) in most programs
        }

        return HotkeyConflict.None;
    }
}
