using SimpleFences.App.Localization;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Models;
using SimpleFences.Shell;

namespace SimpleFences.App.Services;

/// <summary>
/// The app's global keyboard shortcuts (RegisterHotKey, no keyboard hook). Each action has its own shortcut;
/// the status text says whether it works, is turned off, is taken by another program, or is a poor choice.
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private readonly MessageWindow _window;
    private readonly Func<GlobalSettings> _settings;
    private readonly Dictionary<string, GlobalHotkey> _hotkeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _status = new(StringComparer.Ordinal);
    private readonly bool _registerGlobally;
    private bool _suspended;

    /// <param name="registerGlobally">
    /// False for test (sandbox) runs: the shortcuts are checked and shown but never taken from the user's session,
    /// so a test copy can never react to keys pressed in another program.
    /// </param>
    public HotkeyService(MessageWindow window, Func<GlobalSettings> settings, bool registerGlobally = true)
    {
        _window = window;
        _settings = settings;
        _registerGlobally = registerGlobally;
    }

    public void Add(string action, int id, Action handler)
    {
        var hotkey = new GlobalHotkey(_window, id);
        hotkey.Pressed += (_, _) => handler();
        _hotkeys[action] = hotkey;
    }

    public void ApplyAll()
    {
        foreach (string action in _hotkeys.Keys)
        {
            Apply(action);
        }
    }

    /// <summary>Registers the action's current shortcut; returns the status text shown in Settings.</summary>
    public string Apply(string action)
    {
        if (!_hotkeys.TryGetValue(action, out var registration))
        {
            return string.Empty;
        }

        if (_suspended)
        {
            return Status(action);
        }

        var settings = _settings();
        var hotkey = ShortcutActions.Get(settings, action);
        registration.Unregister();
        if (string.IsNullOrEmpty(hotkey.Key))
        {
            return _status[action] = Loc.T("Hotkey_Disabled");
        }

        // Only actions listed earlier count as taken, so a duplicate leaves the first one working.
        var earlier = ShortcutActions.All.TakeWhile(a => a != action).Select(a => ShortcutActions.Get(settings, a));
        var conflict = HotkeyConflicts.Check(hotkey, earlier);
        if (conflict == HotkeyConflict.Duplicate)
        {
            return _status[action] = Loc.F("Hotkey_Duplicate", hotkey);
        }

        if (!_registerGlobally)
        {
            Log.Info($"Sandbox: shortcut {hotkey} for {action} not registered.");
            return _status[action] = Loc.F("Hotkey_Active", hotkey);
        }

        var modifiers = (hotkey.Control ? HotkeyModifiers.Control : 0) | (hotkey.Alt ? HotkeyModifiers.Alt : 0)
            | (hotkey.Shift ? HotkeyModifiers.Shift : 0) | (hotkey.Windows ? HotkeyModifiers.Windows : 0);
        if (!registration.Register(modifiers, VirtualKey(hotkey.Key), out int error))
        {
            Log.Warn($"Hotkey {hotkey} for {action} could not be registered (error {error}).");
            return _status[action] = Loc.F("Hotkey_InUse", hotkey);
        }

        string status = Loc.F("Hotkey_Active", hotkey);
        if (conflict != HotkeyConflict.None)
        {
            status += " " + Loc.T("Hotkey_Warn_" + conflict);
        }

        return _status[action] = status;
    }

    public string Status(string action) => _status.TryGetValue(action, out var status) ? status : string.Empty;

    /// <summary>Shortcut text for menus (empty when off or not working).</summary>
    public string Label(string action) =>
        _hotkeys.TryGetValue(action, out var registration) && registration.IsRegistered ? ShortcutActions.Get(_settings(), action).ToString() : string.Empty;

    /// <summary>While a shortcut is being recorded in Settings, every global shortcut is released.</summary>
    public void Suspend(bool suspended)
    {
        _suspended = suspended;
        if (suspended)
        {
            foreach (var registration in _hotkeys.Values)
            {
                registration.Unregister();
            }
        }
        else
        {
            ApplyAll();
        }
    }

    public void Dispose()
    {
        foreach (var registration in _hotkeys.Values)
        {
            registration.Dispose();
        }

        _hotkeys.Clear();
    }

    private static uint VirtualKey(string key)
    {
        if (key.Length == 1)
        {
            return key[0];
        }

        if (key == "Space")
        {
            return 0x20; // VK_SPACE
        }

        return key.StartsWith('F') && int.TryParse(key.AsSpan(1), out int n) ? (uint)(0x70 + n - 1) : 0;
    }
}
