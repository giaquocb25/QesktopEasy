using System.IO;
using System.Windows;
using System.Windows.Threading;
using SimpleFences.App.Localization;
using SimpleFences.App.Views;
using SimpleFences.Core.Automation;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Models;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Services;

/// <summary>
/// Focus mode, Laptop mode, profiles and the Quick Launcher, plus the suggestion and clean-up services.
/// Everything here reacts to the user or to Windows events; the only timer is the end of a timed Focus session.
/// </summary>
public sealed class AutomationService : IDisposable
{
    private const int CmdProfileBase = NativeMenu.CustomIdBase + 100;
    private const int CmdProfileSave = NativeMenu.CustomIdBase + 1;
    private const int CmdProfileNew = NativeMenu.CustomIdBase + 2;
    private const int CmdProfileRename = NativeMenu.CustomIdBase + 3;
    private const int CmdProfileDelete = NativeMenu.CustomIdBase + 4;
    private const int CmdShowHiddenBoxes = NativeMenu.CustomIdBase + 5;
    private const int CmdFocusOff = NativeMenu.CustomIdBase + 10;
    private const int CmdFocusBase = NativeMenu.CustomIdBase + 20;

    private static readonly int[] FocusMinutes = [25, 50, 90, 0];
    private static (DateTime At, List<LauncherEntry> Entries)? s_startMenu;

    private readonly AppServices _s;
    private readonly BoxCoordinator _boxes;
    private readonly WidgetCoordinator _widgets;
    private readonly WeatherService _weather;
    private readonly DispatcherTimer _focusTimer;
    private LauncherWindow? _launcher;

    public AutomationService(AppServices services, BoxCoordinator boxes, WidgetCoordinator widgets, WeatherService weather, Dispatcher dispatcher)
    {
        _s = services;
        _boxes = boxes;
        _widgets = widgets;
        _weather = weather;
        Suggestions = new SuggestionService(services, boxes, () => !FocusActive && Settings.BoxesVisible, dispatcher);
        Cleanup = new CleanupService(services, boxes, () => boxes.VisibleRects().Concat(widgets.VisibleRects()).ToList());
        _focusTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _focusTimer.Tick += (_, _) => StopFocus();
    }

    public SuggestionService Suggestions { get; }

    public CleanupService Cleanup { get; }

    public bool FocusActive { get; private set; }

    public DateTimeOffset? FocusUntil { get; private set; }

    public bool LaptopActive { get; private set; }

    /// <summary>Focus mode or profile changed (tray tooltip, Quick Actions, Settings).</summary>
    public event Action? StateChanged;

    private GlobalSettings Settings => _s.Config.Settings;

    public void Dispose()
    {
        _focusTimer.Stop();
        Suggestions.Dispose();
        _launcher?.Close();
    }

    // ---- Focus mode -------------------------------------------------------------------------------

    /// <summary>Hides the boxes and every widget except notes, reminders and clocks; pauses suggestions.</summary>
    public void StartFocus(TimeSpan? duration)
    {
        FocusActive = true;
        FocusUntil = duration is { } d ? DateTimeOffset.Now + d : null;
        _boxes.HideAll();
        _widgets.SetFocus(true);
        _focusTimer.Stop();
        if (duration is { } wait)
        {
            _focusTimer.Interval = wait;
            _focusTimer.Start();
        }

        Log.Info($"Focus mode on{(duration is { } t ? $" for {t.TotalMinutes:0} min" : string.Empty)}.");
        StateChanged?.Invoke();
    }

    public void StopFocus()
    {
        if (!FocusActive)
        {
            return;
        }

        FocusActive = false;
        FocusUntil = null;
        _focusTimer.Stop();
        if (Settings.BoxesVisible)
        {
            _boxes.ShowAll();
        }

        _widgets.SetFocus(false);
        Log.Info("Focus mode off.");
        _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.T("Focus_Ended"));
        StateChanged?.Invoke();
    }

    public void ToggleFocus()
    {
        if (FocusActive)
        {
            StopFocus();
        }
        else
        {
            StartFocus(null);
        }
    }

    /// <summary>Durations to choose from, or "turn off" while active.</summary>
    public void ShowFocusMenu(POINT point)
    {
        if (FocusActive)
        {
            var off = new List<MenuEntry> { MenuEntry.Item(CmdFocusOff, Loc.T("Focus_TurnOff")) };
            if (NativeMenu.Show(_s.Messages, off, point) == CmdFocusOff)
            {
                StopFocus();
            }

            return;
        }

        var entries = FocusMinutes.Select((m, i) => MenuEntry.Item(CmdFocusBase + i, m == 0 ? Loc.T("Focus_UntilOff") : Loc.F("Focus_ForMinutes", m))).ToList();
        int cmd = NativeMenu.Show(_s.Messages, entries, point);
        if (cmd >= CmdFocusBase && cmd - CmdFocusBase < FocusMinutes.Length)
        {
            int minutes = FocusMinutes[cmd - CmdFocusBase];
            StartFocus(minutes == 0 ? null : TimeSpan.FromMinutes(minutes));
        }
    }

    public string FocusStatus => !FocusActive ? string.Empty
        : FocusUntil is { } until ? Loc.F("Focus_ActiveUntil", until.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture))
        : Loc.T("Focus_Active");

    // ---- Laptop mode --------------------------------------------------------------------------------

    /// <summary>
    /// Called with the power state on startup and whenever it changes (an event from Windows): on battery (or always,
    /// if chosen) the clocks stop showing seconds and the weather is refreshed less often; the graphics level is
    /// lowered by the caller.
    /// </summary>
    public void UpdateLaptopMode(bool onBattery)
    {
        bool active = Settings.LaptopMode == LaptopMode.On || (Settings.LaptopMode == LaptopMode.Auto && onBattery);
        if (active == LaptopActive)
        {
            return;
        }

        LaptopActive = active;
        _widgets.SetLaptopMode(active);
        _weather.SetSlowMode(active);
        Log.Info($"Laptop mode {(active ? "on" : "off")} ({Settings.LaptopMode}, on battery: {onBattery}).");
    }

    // ---- Profiles -----------------------------------------------------------------------------------

    public IReadOnlyList<ProfileModel> Profiles => Settings.Profiles;

    /// <summary>The three ready-made profiles are created the first time profiles are used.</summary>
    public void EnsureProfiles()
    {
        if (Settings.Profiles.Count > 0)
        {
            return;
        }

        Settings.Profiles = Core.Automation.Profiles.CreateDefaults(_s.Config, kind => Loc.T("Profile_" + kind));
        Settings.ActiveProfileId = Settings.Profiles.First(p => p.Kind == ProfileKind.Personal).Id;
        _s.Saver.Request();
    }

    public void ShowProfileMenu(POINT point, Window? owner)
    {
        EnsureProfiles();
        var active = Settings.Profiles.FirstOrDefault(p => p.Id == Settings.ActiveProfileId);
        var entries = Settings.Profiles.Select((p, i) => MenuEntry.Item(CmdProfileBase + i, p.Name, isChecked: p == active)).ToList();
        entries.Add(MenuEntry.Separator);
        if (active is not null)
        {
            entries.Add(MenuEntry.Item(CmdProfileSave, Loc.F("Profile_SaveCurrent", active.Name)));
            entries.Add(MenuEntry.Item(CmdProfileRename, Loc.T("Profile_Rename")));
            entries.Add(MenuEntry.Item(CmdProfileDelete, Loc.T("Profile_Delete"), enabled: Settings.Profiles.Count > 1));
        }

        entries.Add(MenuEntry.Item(CmdProfileNew, Loc.T("Profile_New")));
        int hidden = _boxes.HiddenBoxCount;
        if (hidden > 0)
        {
            entries.Add(MenuEntry.Separator);
            entries.Add(MenuEntry.Item(CmdShowHiddenBoxes, Loc.F("Profile_ShowHiddenBoxes", hidden)));
        }

        int cmd = NativeMenu.Show(_s.Messages, entries, point);
        switch (cmd)
        {
            case >= CmdProfileBase when cmd - CmdProfileBase < Settings.Profiles.Count:
                Switch(Settings.Profiles[cmd - CmdProfileBase].Id);
                break;
            case CmdProfileSave when active is not null:
                Core.Automation.Profiles.Capture(active, _s.Config);
                _s.Saver.Request();
                _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Profile_Saved", active.Name));
                break;
            case CmdProfileNew:
                NewProfile(owner);
                break;
            case CmdProfileRename when active is not null:
                Rename(active.Id, owner);
                break;
            case CmdProfileDelete when active is not null:
                Delete(active.Id, owner);
                break;
            case CmdShowHiddenBoxes:
                _boxes.ShowHiddenBoxes();
                break;
        }
    }

    public void Switch(string profileId)
    {
        if (Settings.Profiles.FirstOrDefault(p => p.Id == profileId) is not { } target || target.Id == Settings.ActiveProfileId)
        {
            return;
        }

        Core.Automation.Profiles.Switch(_s.Config, target);
        _boxes.ReloadAll();
        _widgets.ReloadAll();
        if (FocusActive)
        {
            _boxes.HideAll();
            _widgets.SetFocus(true);
        }

        _s.Saver.Request();
        Log.Info($"Profile switched to {target.Kind} '{target.Name}'.");
        _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Profile_Switched", target.Name));
        StateChanged?.Invoke();
    }

    public void NewProfile(Window? owner)
    {
        EnsureProfiles();
        if (TextInputDialog.Ask(Loc.T("Profile_NewTitle"), Loc.T("Profile_NewPrompt"), Loc.T("Profile_DefaultName"), ProfileModel.MaxNameLength, owner) is not { } name)
        {
            return;
        }

        var profile = new ProfileModel { Name = name, Kind = ProfileKind.Custom };
        Core.Automation.Profiles.Capture(profile, _s.Config); // starts as the current arrangement
        Settings.Profiles.Add(profile);
        Core.Automation.Profiles.Switch(_s.Config, profile);
        _s.Saver.Request();
        StateChanged?.Invoke();
    }

    public void Rename(string profileId, Window? owner)
    {
        if (Settings.Profiles.FirstOrDefault(p => p.Id == profileId) is not { } profile
            || TextInputDialog.Ask(Loc.T("Profile_RenameTitle"), Loc.T("Profile_NewPrompt"), profile.Name, ProfileModel.MaxNameLength, owner) is not { } name)
        {
            return;
        }

        profile.Name = name;
        _s.Saver.Request();
        StateChanged?.Invoke();
    }

    /// <summary>Deleting a profile only forgets an arrangement: boxes, widgets and files are untouched.</summary>
    public void Delete(string profileId, Window? owner)
    {
        if (Settings.Profiles.Count <= 1 || Settings.Profiles.FirstOrDefault(p => p.Id == profileId) is not { } profile
            || !MessageDialog.Confirm(Loc.T("Profile_DeleteTitle"), Loc.F("Profile_DeleteMessage", profile.Name), Loc.T("Profile_DeleteConfirm"), owner: owner))
        {
            return;
        }

        Settings.Profiles.Remove(profile);
        if (Settings.ActiveProfileId == profile.Id)
        {
            Settings.ActiveProfileId = Settings.Profiles[0].Id;
        }

        _s.Saver.Request();
        StateChanged?.Invoke();
    }

    public string ActiveProfileName => Settings.Profiles.FirstOrDefault(p => p.Id == Settings.ActiveProfileId)?.Name ?? string.Empty;

    // ---- Quick Launcher -------------------------------------------------------------------------------

    public void ShowLauncher()
    {
        if (_launcher is { } open)
        {
            open.Close();
            return;
        }

        var window = new LauncherWindow(LauncherEntries(), _s.Icons)
        {
            Open = path =>
            {
                var result = ShellLauncher.Open(path);
                if (!result.Success)
                {
                    Log.Warn($"Launcher could not open '{path}' (error {result.Win32Error}).");
                }
            },
        };
        window.Closed += (_, _) =>
        {
            if (_launcher == window)
            {
                _launcher = null;
            }
        };
        _launcher = window;
        window.Show();
        window.Activate(); // asked for by the user (shortcut or Quick Actions)
    }

    /// <summary>Items in boxes, on the Desktop and in the Start menu (the Start menu list is kept for 10 minutes).</summary>
    public IReadOnlyList<LauncherEntry> LauncherEntries()
    {
        var entries = new List<LauncherEntry>();
        foreach (var box in _boxes.Entries)
        {
            entries.AddRange(box.ViewModel.Items.Select(i => new LauncherEntry(i.DisplayName, i.FullPath, Loc.F("Launcher_FromBox", box.Model.Name))));
        }

        try
        {
            string storage = Path.GetFullPath(_s.Storage.RootPath);
            foreach (string path in Directory.EnumerateFileSystemEntries(_s.Storage.DesktopPath))
            {
                if (!string.Equals(Path.GetFullPath(path), storage, StringComparison.OrdinalIgnoreCase)
                    && (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                {
                    entries.Add(new LauncherEntry(Path.GetFileName(path), path, Loc.T("Launcher_FromDesktop")));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Launcher: Desktop not readable.", ex);
        }

        entries.AddRange(StartMenu());
        return entries;
    }

    private static List<LauncherEntry> StartMenu()
    {
        if (s_startMenu is { } cached && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(10))
        {
            return cached.Entries;
        }

        var result = new List<LauncherEntry>();
        foreach (var folder in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
        {
            string root = Environment.GetFolderPath(folder);
            if (!Directory.Exists(root))
            {
                continue;
            }

            try
            {
                foreach (string path in Directory.EnumerateFiles(root, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 }))
                {
                    string name = Path.GetFileName(path);
                    string ext = Path.GetExtension(path);
                    if ((ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase))
                        && !name.Contains("uninstall", StringComparison.OrdinalIgnoreCase) && !name.Contains("gỡ", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(new LauncherEntry(name, path, Loc.T("Launcher_FromStart")));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Launcher: Start menu folder not readable.", ex);
            }
        }

        s_startMenu = (DateTime.UtcNow, result);
        return result;
    }
}
