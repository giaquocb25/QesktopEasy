using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.App.Views;
using SimpleFences.App.Views.Settings;
using SimpleFences.Core.Automation;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;
using SimpleFences.Core.Widgets;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;
using SimpleFences.Storage;

namespace SimpleFences.App.Services;

/// <summary>Composition root and lifetime of the running application.</summary>
public sealed class AppController : ISettingsHost, IDisposable
{
    private const int ToggleHotkeyId = 0x5F10;
    private const int QuickActionsHotkeyId = 0x5F11;
    private const int LauncherHotkeyId = 0x5F12;
    private const int FocusHotkeyId = 0x5F13;
    private const int ScreenshotHotkeyId = 0x5F14;
    private const int RecordHotkeyId = 0x5F15;
    private const int ConverterHotkeyId = 0x5F16;
    private const int TrayConverter = NativeMenu.CustomIdBase + 23;
    private const int TrayCalendar = NativeMenu.CustomIdBase + 24;
    private const int TrayCaptureRegion = NativeMenu.CustomIdBase + 16;
    private const int TrayCaptureScreen = NativeMenu.CustomIdBase + 17;
    private const int TrayCaptureWindow = NativeMenu.CustomIdBase + 18;
    private const int TrayRecord = NativeMenu.CustomIdBase + 19;
    private const int TrayScreenshotFolder = NativeMenu.CustomIdBase + 20;
    private const int TrayVideoFolder = NativeMenu.CustomIdBase + 21;
    private const int TrayCaptureMonitorBase = NativeMenu.CustomIdBase + 30; // up to 16 monitors
    private const int TrayUpdate = NativeMenu.CustomIdBase + 22;
    private const int TrayLauncher = NativeMenu.CustomIdBase + 11;
    private const int TrayFocus = NativeMenu.CustomIdBase + 12;
    private const int TrayProfiles = NativeMenu.CustomIdBase + 13;
    private const int TrayCleanup = NativeMenu.CustomIdBase + 14;
    private const int TrayCleanupUndo = NativeMenu.CustomIdBase + 15;
    private const int TrayQuickActions = NativeMenu.CustomIdBase + 10;
    private const int TrayToggle = NativeMenu.CustomIdBase + 1;
    private const int TrayNewBox = NativeMenu.CustomIdBase + 2;
    private const int TrayDraw = NativeMenu.CustomIdBase + 3;
    private const int TraySaveSnapshot = NativeMenu.CustomIdBase + 4;
    private const int TrayManageSnapshots = NativeMenu.CustomIdBase + 5;
    private const int TrayRestoreAll = NativeMenu.CustomIdBase + 6;
    private const int TrayOpenStorage = NativeMenu.CustomIdBase + 7;
    private const int TraySettings = NativeMenu.CustomIdBase + 8;
    private const int TrayExit = NativeMenu.CustomIdBase + 9;
    private const int TrayRestoreBase = NativeMenu.CustomIdBase + 100;
    private const int TrayWidgetBase = NativeMenu.CustomIdBase + 50;

    private readonly Dispatcher _dispatcher;
    private AppServices _s = null!;
    private BoxCoordinator _boxes = null!;
    private BackupService _backup = null!;
    private WidgetDataService? _widgetData;
    private WeatherService? _weather;
    private WidgetCoordinator? _widgets;
    private ReminderService? _reminders;
    private AutomationService? _automation;
    private CaptureService? _capture;
    private UpdateService? _updates;
    private TrayIcon? _tray;
    private HotkeyService? _hotkeys;
    private DesktopLayerKeeper? _keeper;
    private CalendarService? _calendar;
    private Views.ConverterWindow? _converter;
    private FolderWatcher? _watcher;
    private MemoryTrimmer? _trimmer;
    private IntPtr _trayIconHandle;
    private SettingsWindow? _settingsWindow;
    private QuickActionsWindow? _quickActions;
    private DateTime _quickActionsClosedAt;
    private bool _onboarding;
    private ThemePreference _appliedTheme;
    private bool _appliedThumbnails;
    private bool _appliedHidePublic;
    private Task _startupRegistration = Task.CompletedTask;
    private readonly FrostedBackdrop _frost = new();
    private EffectiveGraphics? _graphics;
    private bool _drawing;
    private bool _disposed;

    public AppController(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public AppConfig Config => _s.Config;

    public string StorageFolderPath => _s.Storage.RootPath;

    public string DataFolderPath => _s.Environment.Paths.DataDirectory;

    private Window? Owner => _settingsWindow is { IsVisible: true } w ? w : null;

    // ---- Startup ---------------------------------------------------------------------------

    public void Start(CommandLineOptions options)
    {
        var stopwatch = Stopwatch.StartNew();
        var phases = new System.Text.StringBuilder();
        long lastMark = 0;
        void Mark(string phase)
        {
            long now = stopwatch.ElapsedMilliseconds;
            phases.Append(phases.Length == 0 ? "" : ", ").Append(phase).Append(' ').Append(now - lastMark);
            lastMark = now;
        }

        var env = AppEnvironment.Detect();
        env.Paths.EnsureCreated();
        Log.Configure(env.Paths.LogsDirectory);
        ShellLog.Sink = (message, ex) => Log.Warn(message, ex);
        bool elevated = SystemInfo.IsProcessElevated();
        Log.Info($"Qesktop Easy {typeof(AppController).Assembly.GetName().Version} starting; Windows build {SystemInfo.WindowsBuild}; elevated={elevated}; sandbox={env.IsSandbox}.");
        NativeMenu.InitializeTheme();
        Mark("env+log+theme");

        var store = new ConfigStore(env.Paths);
        var load = store.Load();
        var config = load.Config;
        Mark("config load");
        Loc.SetLanguage(config.Settings.Language);
        if (load.IsFirstRun)
        {
            config.Settings.StorageFolderName = BoxStorage.ChooseStorageFolderName(env.DesktopPath);
        }

        var storage = new BoxStorage(env.DesktopPath, config.Settings.StorageFolderName, env.PublicDesktopPath);
        try
        {
            storage.EnsureRoot(Loc.T("Storage_Readme"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Cannot create the box storage folder '{storage.RootPath}'.", ex);
        }

        var journal = new MoveJournal(env.Paths.MovesLog);
        string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, App.Id + ".exe");
        var elevatedEditor = new ElevatedAttributeEditor(exePath, env.Paths.DataDirectory, disabled: env.IsSandbox);
        _s = new AppServices
        {
            Environment = env,
            Store = store,
            Config = config,
            Storage = storage,
            Journal = journal,
            Elevated = elevatedEditor,
            Transfers = new FileTransferService(storage, new ShellShortcutWriter(), journal, SystemInfo.NotifyItemChanged, elevatedEditor),
            Snapshots = new SnapshotStore(env.Paths),
            Saver = new SaveScheduler(store, () => _s.Config),
            Icons = new IconCache(),
            Messages = new MessageWindow("Main"),
            ExePath = exePath,
            Accent = ThemeInfo.AccentColor(),
        };
        _s.Saver.SaveFailed += _ => _tray?.ShowNotification(Loc.T("App_Name"), Loc.T("Save_Failed"), warning: true); // details are in the log

        SyncThemeWithWindows(force: false);
        _appliedTheme = config.Settings.Theme;
        _appliedThumbnails = config.Settings.ShowThumbnails;
        _appliedHidePublic = config.Settings.HidePublicItems;

        // Items hidden earlier follow the current "hide completely" setting (own Desktop only; no elevation).
        if (_s.Transfers.ApplySuperHide(config.HiddenItems, config.Settings.SuperHide) > 0)
        {
            _s.Saver.Request();
        }

        int recovered = RecoverOrphanFolders();
        Mark("storage+services");

        _boxes = new BoxCoordinator(_s);
        _widgetData = new WidgetDataService(env.Paths, _dispatcher);
        _weather = new WeatherService(env.Paths, _dispatcher);
        _widgets = new WidgetCoordinator(_s, _widgetData, _weather, () => _boxes.VisibleRects());
        _widgets.Changed += () => _settingsWindow?.ViewModel.RefreshWidgets();
        _widgets.ConverterRequested += ShowConverter;
        _widgets.CalendarSettingsChanged += () =>
        {
            _s.Saver.Request();
            _settingsWindow?.ViewModel.RefreshFromConfig();
            _calendar?.Check();
        };
        _automation = new AutomationService(_s, _boxes, _widgets, _weather, _dispatcher);
        _automation.StateChanged += () =>
        {
            UpdateTrayTooltip();
            _settingsWindow?.ViewModel.RefreshAutomation();
        };
        UpdateGraphics(); // before any box window exists: windows are created plain or layered accordingly
        Mark("box/widget/automation services");
        _boxes.OpenSettingsRequested += () => OpenSettings();
        _boxes.DrawRequested += StartDraw;
        _boxes.ToggleRequested += ToggleVisibility;
        _boxes.DefaultStyleChanged += () =>
        {
            _widgets.ApplyAllStyles();
            _settingsWindow?.ViewModel.RefreshFromConfig();
        };
        _backup = new BackupService(_s, _boxes, _widgetData, AfterConfigReplaced);

        _keeper = new DesktopLayerKeeper(_s.Messages, () => _boxes.VisibleHandles().Concat(_widgets.VisibleHandles()).ToList());
        _keeper.ForegroundChanged += (_, _) => _boxes.ClearSelections();
        _s.Keeper = _keeper;
        _capture = new CaptureService(_s, _dispatcher);
        _capture.StateChanged += UpdateTrayTooltip;
        Mark("graphics+backup+keeper+capture");
        _boxes.ReconcileHiddenItems();
        LoadBoxesWhenDesktopReady();
        Mark("boxes+widgets shown");

        _watcher = new FolderWatcher(storage.RootPath, _dispatcher);
        _watcher.FoldersChanged += names => _boxes.RefreshFolders(names);
        _watcher.EverythingChanged += () => _boxes.RefreshAll();

        SetupTray();
        RetryTrayUntilAdded();
        Mark("watcher+tray");
        _hotkeys = new HotkeyService(_s.Messages, () => Config.Settings, registerGlobally: !env.IsSandbox);
        _hotkeys.Add(ShortcutActions.ToggleBoxes, ToggleHotkeyId, ToggleVisibility);
        _hotkeys.Add(ShortcutActions.QuickActions, QuickActionsHotkeyId, ShowQuickActions);
        _hotkeys.Add(ShortcutActions.Launcher, LauncherHotkeyId, () => _automation.ShowLauncher());
        _hotkeys.Add(ShortcutActions.Focus, FocusHotkeyId, () => _automation.ToggleFocus());
        _hotkeys.Add(ShortcutActions.Screenshot, ScreenshotHotkeyId, () => _capture.ScreenshotRegion());
        _hotkeys.Add(ShortcutActions.ScreenRecord, RecordHotkeyId, () => _capture.ToggleRecording(Owner));
        _hotkeys.Add(ShortcutActions.Converter, ConverterHotkeyId, () => ShowConverter([]));
        ApplyShortcuts();
        ApplyStartupRegistration();
        ApplyDesktopMenuRegistration();
        ApplyFileDialogAccess();
        Mark("hotkeys+registration");
        _reminders = new ReminderService(_widgetData, _dispatcher, (title, text) => _tray?.ShowNotification(title, text));
        _reminders.Check(); // reminders missed while Qesktop Easy was not running are announced once
        _calendar = new CalendarService(_widgetData, _dispatcher, () => Config.Settings, (title, text) => _tray?.ShowNotification(title, text));
        _calendar.DayChanged += () => _widgets.RefreshCalendars();
        _calendar.Check(); // today's holidays and marked days, once a day
        _updates = new UpdateService(_s, _dispatcher);
        _updates.StateChanged += () => _settingsWindow?.ViewModel.RefreshUpdates();
        _updates.Start(); // first look a few minutes after startup, then every 14 days
        Mark("reminders+calendar+updates");

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnding += OnSessionEnding;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        _keeper.Settle();

        ReportStartupProblems(load, recovered, elevated);
        _backup.AutoSnapshotIfDue();
        _s.Saver.Flush();
        Mark("system events+settle+snapshot+save");

        var uptime = DateTime.Now - Process.GetCurrentProcess().StartTime;
        Log.Info($"Startup finished: {stopwatch.ElapsedMilliseconds} ms in controller, {uptime.TotalMilliseconds:0} ms since process start; {config.Boxes.Count} boxes. Phases (ms): {phases}.");

        // Once icons and thumbnails have loaded, the memory used to start up is handed back (and again after any window closes).
        _trimmer = new MemoryTrimmer(_dispatcher, TimeSpan.FromSeconds(20), () => _capture?.IsRecording != true);
        _trimmer.Schedule();

        if (load.IsFirstRun || !config.Settings.FirstRunCompleted)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, ShowOnboarding);
        }
        else if (options.Command is not (StartupCommand.None or StartupCommand.Autostart))
        {
            // A plain start stays quiet (boxes + tray icon). Settings opens only when asked for, or when
            // the user launches SimpleFences again while it is already running (handled via the pipe).
            HandleCommand(options);
        }
    }

    /// <summary>
    /// Started at logon the app can be quicker than Explorer. Boxes are shown once the desktop window exists, so
    /// they are anchored right above it and never appear on the logon screen.
    /// </summary>
    private void LoadBoxesWhenDesktopReady()
    {
        if (DesktopLayer.FindDesktopHost() != IntPtr.Zero)
        {
            LoadDesktopObjects();
            return;
        }

        Log.Info("The desktop is not ready yet (started before Explorer); waiting for it.");
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            bool ready = DesktopLayer.FindDesktopHost() != IntPtr.Zero;
            if (_disposed || (!ready && clock.Elapsed < TimeSpan.FromSeconds(60)))
            {
                if (_disposed)
                {
                    timer.Stop();
                }

                return;
            }

            timer.Stop();
            Log.Info(ready ? $"Desktop ready after {clock.ElapsedMilliseconds} ms; showing boxes." : "No desktop window after 60 s; showing boxes anyway.");
            LoadDesktopObjects();
            _keeper?.Settle();
            _tray?.EnsureAdded();
        };
        timer.Start();
    }

    private void LoadDesktopObjects()
    {
        _boxes.LoadAll();
        _widgets!.SetVisible(Config.Settings.BoxesVisible);
        _widgets.LoadAll();
        _automation?.Suggestions.Apply(); // watches the Desktop for new items (if enabled)
        UpdateGraphics(); // Laptop mode needs the widgets and the weather service
    }

    private void UpdateTrayTooltip()
    {
        string tooltip = _capture?.IsRecording == true ? Loc.T("Tray_TooltipRecording")
            : _automation?.FocusActive == true ? _automation.FocusStatus
            : Loc.T(Config.Settings.BoxesVisible ? "Tray_Tooltip" : "Tray_TooltipHidden");
        _tray?.SetTooltip(tooltip);
    }

    /// <summary>Retries the tray icon for a minute when the taskbar was not there yet at startup.</summary>
    private void RetryTrayUntilAdded()
    {
        if (_tray is null || _tray.IsAdded)
        {
            return;
        }

        int attempts = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (_disposed || _tray is null || _tray.EnsureAdded() || ++attempts >= 60)
            {
                timer.Stop();
                Log.Info(_tray?.IsAdded == true ? $"Tray icon added after {attempts + 1} s." : "Tray icon could not be added.");
            }
        };
        timer.Start();
    }

    /// <summary>Commands from the command line or from a second launch (named pipe).</summary>
    public void HandleCommand(CommandLineOptions options)
    {
        if (_disposed)
        {
            return;
        }

        switch (options.Command)
        {
            case StartupCommand.NewBox:
                _boxes.CreateBox(near: options.Point ?? CursorPoint());
                break;
            case StartupCommand.Settings:
            case StartupCommand.None:
                OpenSettings();
                break;
            case StartupCommand.Toggle:
                ToggleVisibility();
                break;
            case StartupCommand.Draw:
                StartDraw();
                break;
            case StartupCommand.QuickActions:
                ShowQuickActions();
                break;
            case StartupCommand.Converter:
                ShowConverter(options.Files ?? []);
                break;
            case StartupCommand.Exit:
                Log.Info("Exit requested by command.");
                Application.Current.Shutdown();
                break;
        }
    }

    // ---- Tray -----------------------------------------------------------------------------

    private void SetupTray()
    {
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        _trayIconHandle = IconLoader.LoadFromFile(icon, IconLoader.TrayIconSize());
        if (_trayIconHandle == IntPtr.Zero)
        {
            Log.Warn($"Tray icon file '{icon}' not found; using the icon embedded in the executable.");
            _trayIconHandle = IconLoader.LoadFromExecutable(_s.ExePath, small: true);
        }
        _tray = new TrayIcon(_s.Messages, _trayIconHandle, Loc.T("Tray_Tooltip"));
        if (_s.Environment.IsSandbox)
        {
            _tray.NotificationSink = (title, text) => Log.Info($"Sandbox notification (not shown): {title} — {text.Replace('\n', ' ')}");
        }

        _s.Tray = _tray;
        _tray.Click += (_, _) => ShowQuickActions();
        _tray.ContextMenuRequested += (_, point) => ShowTrayMenu(point);
        _tray.TaskbarRecreated += (_, _) =>
        {
            Log.Info("Explorer restarted (TaskbarCreated); re-anchoring boxes.");
            _boxes.RepositionAll();
            _widgets?.RepositionAll();
            _keeper?.Settle();
        };
    }

    private void ShowTrayMenu(POINT point)
    {
        var snapshots = _s.Snapshots.List().Take(6).ToList();
        var restoreItems = snapshots
            .Select((s, i) => MenuEntry.Item(TrayRestoreBase + i, $"{s.Name}  ({s.CreatedAt.LocalDateTime:dd/MM HH:mm})"))
            .ToList();
        if (restoreItems.Count == 0)
        {
            restoreItems.Add(MenuEntry.Item(0, Loc.T("Tray_NoSnapshots"), enabled: false));
        }

        restoreItems.Add(MenuEntry.Separator);
        restoreItems.Add(MenuEntry.Item(TrayManageSnapshots, Loc.T("Tray_ManageSnapshots")));

        string hotkey = _hotkeys?.Label(ShortcutActions.ToggleBoxes) ?? string.Empty;
        string quick = _hotkeys?.Label(ShortcutActions.QuickActions) ?? string.Empty;
        string WithShortcut(string text, string action) => text + (_hotkeys?.Label(action) is { Length: > 0 } k ? "\t" + k : string.Empty);
        bool recording = _capture?.IsRecording == true;
        var monitors = DisplayMonitors.GetAll().Take(16).ToList();
        var captureItems = new List<MenuEntry>
        {
            MenuEntry.Item(TrayCaptureRegion, WithShortcut(Loc.T("Tray_CaptureRegion"), ShortcutActions.Screenshot)),
            MenuEntry.Item(TrayCaptureScreen, Loc.T("Tray_CaptureScreen")),
        };
        if (monitors.Count > 1)
        {
            captureItems.AddRange(monitors.Select((m, i) => MenuEntry.Item(TrayCaptureMonitorBase + i, Loc.F("Tray_CaptureMonitor", RecordingOptionsWindow.MonitorLabel(m, i)))));
        }

        captureItems.Add(MenuEntry.Item(TrayCaptureWindow, Loc.T("Tray_CaptureWindow")));
        captureItems.Add(MenuEntry.Separator);
        captureItems.Add(MenuEntry.Item(TrayRecord, WithShortcut(Loc.T(recording ? "Tray_RecordStop" : "Tray_Record"), ShortcutActions.ScreenRecord)));
        captureItems.Add(MenuEntry.Separator);
        captureItems.Add(MenuEntry.Item(TrayScreenshotFolder, Loc.T("Tray_ScreenshotFolder")));
        captureItems.Add(MenuEntry.Item(TrayVideoFolder, Loc.T("Tray_VideoFolder")));

        var entries = new List<MenuEntry>
        {
            MenuEntry.Item(TrayToggle, Loc.T(Config.Settings.BoxesVisible ? "Tray_HideAll" : "Tray_ShowAll") + (hotkey.Length > 0 ? "\t" + hotkey : string.Empty), isDefault: true),
            MenuEntry.Item(TrayQuickActions, Loc.T("Tray_QuickActions") + (quick.Length > 0 ? "\t" + quick : string.Empty)),
            MenuEntry.Item(TrayLauncher, Loc.T("Tray_Launcher") + (_hotkeys?.Label(ShortcutActions.Launcher) is { Length: > 0 } l ? "\t" + l : string.Empty)),
            MenuEntry.Item(TrayConverter, Loc.T("Tray_Converter") + (_hotkeys?.Label(ShortcutActions.Converter) is { Length: > 0 } c ? "\t" + c : string.Empty)),
            MenuEntry.Item(TrayCalendar, Loc.T("Tray_Calendar")),
            MenuEntry.Item(TrayFocus, Loc.T(_automation?.FocusActive == true ? "Tray_FocusOff" : "Tray_Focus")),
            MenuEntry.Item(TrayProfiles, Loc.T("Tray_Profiles")),
            MenuEntry.Submenu(Loc.T("Tray_Capture"), captureItems),
            MenuEntry.Separator,
            MenuEntry.Item(TrayCleanup, Loc.T("Tray_Cleanup")),
            MenuEntry.Item(TrayCleanupUndo, Loc.T("Tray_CleanupUndo"), enabled: _automation?.Cleanup.CanUndo == true),
            MenuEntry.Separator,
            MenuEntry.Item(TrayNewBox, Loc.T("Tray_NewBox")),
            MenuEntry.Item(TrayDraw, Loc.T("Tray_Draw")),
            MenuEntry.Submenu(Loc.T("Tray_AddWidget"), Enum.GetValues<WidgetKind>()
                .Select(k => MenuEntry.Item(TrayWidgetBase + (int)k, Loc.T("Widget_" + k))).ToList()),
            MenuEntry.Separator,
            MenuEntry.Item(TraySaveSnapshot, Loc.T("Tray_SaveSnapshot")),
            MenuEntry.Submenu(Loc.T("Tray_RestoreSnapshot"), restoreItems),
            MenuEntry.Item(TrayRestoreAll, Loc.T("Tray_RestoreAll")),
            MenuEntry.Item(TrayOpenStorage, Loc.T("Tray_OpenStorage")),
            MenuEntry.Separator,
            MenuEntry.Item(TraySettings, Loc.T("Tray_Settings")),
            MenuEntry.Item(TrayExit, Loc.T("Tray_Exit")),
        };
        if (_updates?.Available is { } update)
        {
            entries.InsertRange(0, [MenuEntry.Item(TrayUpdate, Loc.F("Tray_Update", Core.Updates.UpdateCheck.Format(update.Version))), MenuEntry.Separator]);
        }

        if (recording)
        {
            entries.InsertRange(0, [MenuEntry.Item(TrayRecord, Loc.T("Tray_RecordStop")), MenuEntry.Separator]); // always one click away
        }

        int cmd = NativeMenu.Show(_s.Messages, entries, point);
        switch (cmd)
        {
            case TrayUpdate:
                _updates?.ShowWindow(Owner);
                break;
            case TrayCaptureRegion:
                _capture?.ScreenshotRegion();
                break;
            case TrayCaptureScreen:
                _capture?.ScreenshotMonitor();
                break;
            case TrayCaptureWindow:
                _capture?.ScreenshotActiveWindow();
                break;
            case TrayRecord:
                _capture?.ToggleRecording(Owner);
                break;
            case TrayScreenshotFolder:
                _capture?.OpenScreenshotFolder();
                break;
            case TrayVideoFolder:
                _capture?.OpenVideoFolder();
                break;
            case >= TrayCaptureMonitorBase and < TrayWidgetBase when cmd - TrayCaptureMonitorBase < monitors.Count:
                _capture?.ScreenshotMonitor(cmd - TrayCaptureMonitorBase);
                break;
            case TrayToggle:
                ToggleVisibility();
                break;
            case TrayQuickActions:
                ShowQuickActions();
                break;
            case TrayLauncher:
                _automation?.ShowLauncher();
                break;
            case TrayConverter:
                ShowConverter([]);
                break;
            case TrayCalendar:
                ShowCalendar();
                break;
            case TrayFocus:
                _automation?.ShowFocusMenu(point);
                break;
            case TrayProfiles:
                _automation?.ShowProfileMenu(point, Owner);
                break;
            case TrayCleanup:
                _automation?.Cleanup.Run(Owner);
                break;
            case TrayCleanupUndo:
                _automation?.Cleanup.Undo(Owner);
                break;
            case TrayNewBox:
                _boxes.CreateBox();
                break;
            case TrayDraw:
                StartDraw();
                break;
            case TraySaveSnapshot:
                SaveLayoutWithNotification();
                break;
            case TrayManageSnapshots:
                OpenSettings(SettingsPage.Backup);
                break;
            case TrayRestoreAll:
                _boxes.RestoreAllToDesktop(Owner);
                break;
            case TrayOpenStorage:
                OpenStorageFolder();
                break;
            case TraySettings:
                OpenSettings();
                break;
            case TrayExit:
                Application.Current.Shutdown();
                break;
            case >= TrayRestoreBase when cmd - TrayRestoreBase < snapshots.Count:
                _backup.RestoreSnapshot(snapshots[cmd - TrayRestoreBase], Owner);
                _settingsWindow?.ViewModel.RefreshFromConfig();
                break;
            case >= TrayWidgetBase when cmd - TrayWidgetBase < Enum.GetValues<WidgetKind>().Length:
                AddWidget((WidgetKind)(cmd - TrayWidgetBase));
                break;
        }
    }

    // ---- Commands -------------------------------------------------------------------------

    public void ToggleVisibility()
    {
        if (_automation?.FocusActive == true)
        {
            _automation.StopFocus(); // "show" while focusing ends Focus mode
            return;
        }

        _boxes.SetVisible(!Config.Settings.BoxesVisible);
        _widgets?.SetVisible(Config.Settings.BoxesVisible);
        UpdateTrayTooltip();
    }

    public void AddWidget(WidgetKind kind)
    {
        if (_widgets is null)
        {
            return;
        }

        if (!Config.Settings.BoxesVisible)
        {
            _boxes.SetVisible(true);
            _tray?.SetTooltip(Loc.T("Tray_Tooltip"));
        }

        _widgets.Add(kind);
        if (kind == WidgetKind.Weather && Config.Settings.WeatherPlace is null)
        {
            ChooseWeatherPlace(); // the forecast needs a place; nothing is requested until one is chosen
        }
    }

    /// <summary>Asks for the weather place (used by every weather widget); true when one was chosen.</summary>
    public bool ChooseWeatherPlace()
    {
        var picker = new PlacePickerWindow(Config.Settings.WeatherPlace) { Owner = Owner };
        if (picker.ShowDialog() != true || picker.Result is not { } place)
        {
            return false;
        }

        Config.Settings.WeatherPlace = place;
        _widgets?.ApplyWeatherSettings();
        _settingsWindow?.ViewModel.RefreshWidgets();
        return true;
    }

    /// <summary>Quick Actions → "Reminder": opens the editor, and adds a reminders widget if there is none.</summary>
    private void NewReminder()
    {
        if (_widgets is null)
        {
            return;
        }

        if (_widgets.Entries.All(e => e.Model.Kind != WidgetKind.Reminders))
        {
            AddWidget(WidgetKind.Reminders);
        }

        _widgets.AddReminderWithCustomTime(string.Empty);
    }

    public void StartDraw()
    {
        if (_drawing)
        {
            return;
        }

        _drawing = true;
        try
        {
            var overlay = new DrawBoxOverlay();
            if (overlay.ShowDialog() == true && overlay.Result is { } rect)
            {
                _boxes.CreateBoxFromRegion(rect);
            }
        }
        finally
        {
            _drawing = false;
        }
    }

    public void OpenSettings(SettingsPage? page = null, Rect? placement = null, WindowState state = WindowState.Normal)
    {
        if (page is { } wanted && SettingsNavigation.IsAdvanced(wanted))
        {
            Config.Settings.ShowAdvancedSettings = true; // asked for an advanced page directly: list them
        }

        if (_settingsWindow is { } open)
        {
            if (page is { } p)
            {
                open.ViewModel.RefreshFromConfig();
                open.ViewModel.SelectedPage = p;
            }

            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        var preview = CreatePreviewBox();
        var vm = new SettingsViewModel(this, preview);
        if (page is { } selected)
        {
            vm.SelectedPage = selected;
        }

        _settingsWindow = new SettingsWindow(vm);
        ApplyPreviewStyle();
        if (placement is { } bounds)
        {
            _settingsWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            (_settingsWindow.Left, _settingsWindow.Top, _settingsWindow.Width, _settingsWindow.Height) = (bounds.X, bounds.Y, bounds.Width, bounds.Height);
            _settingsWindow.WindowState = state == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        }

        var window = _settingsWindow;
        window.Closed += (_, _) =>
        {
            if (_settingsWindow == window)
            {
                _settingsWindow = null;
            }

            _s.Saver.Flush();
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private BoxViewModel CreatePreviewBox()
    {
        var vm = new BoxViewModel(new BoxModel { Name = Loc.T("Preview_BoxName") });
        vm.ApplyStyle(Config.DefaultStyle, _s.Accent, Config.Settings.ShowShortcutArrows);
        vm.LinkOverlay = _s.Icons.LinkOverlay;
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var samples = new[]
        {
            new BoxItem(Path.Combine(windows, "Web"), Loc.T("Preview_Folder"), true, DateTime.UtcNow, 0),
            new BoxItem(Path.Combine(windows, "System32", "notepad.exe"), Loc.T("Preview_App") + ".lnk", false, DateTime.UtcNow, 0),
            new BoxItem(Path.Combine(windows, "explorer.exe"), Loc.T("Preview_Explorer") + ".lnk", false, DateTime.UtcNow, 0),
            new BoxItem(Path.Combine(_s.Environment.Paths.DataDirectory, "preview.txt"), Loc.T("Preview_Document"), false, DateTime.UtcNow, 0),
        };
        vm.SyncItems(samples);
        _ = LoadPreviewIconsAsync(vm);
        return vm;
    }

    private async Task LoadPreviewIconsAsync(BoxViewModel vm)
    {
        foreach (var item in vm.Items.ToList())
        {
            var (image, _) = await _s.Icons.GetAsync(item.FullPath, item.Item.LastWriteTimeUtc, 48, false);
            item.Icon = image;
        }
    }

    // ---- ISettingsHost --------------------------------------------------------------------

    public void OnSettingsChanged(SettingsChange change)
    {
        var settings = Config.Settings;
        switch (change)
        {
            case SettingsChange.Appearance:
                if (settings.Theme != _appliedTheme)
                {
                    _appliedTheme = settings.Theme;
                    Config.DefaultStyle.ApplyThemeColors(ThemeInfo.Resolve(settings.Theme));
                }

                bool reloadIcons = settings.ShowThumbnails != _appliedThumbnails;
                _appliedThumbnails = settings.ShowThumbnails;
                _boxes.ApplyAllStyles(reloadIcons);
                _widgets?.ApplyAllStyles();
                ApplyPreviewStyle();
                break;
            case SettingsChange.Calendar:
                _widgets?.RefreshCalendars();
                _calendar?.Check();
                break;
            case SettingsChange.Weather:
                _widgets?.ApplyWeatherSettings();
                break;
            case SettingsChange.Behavior:
                _automation?.Suggestions.Apply(); // smart suggestions on/off
                break;
            case SettingsChange.Graphics:
                UpdateGraphics();
                break;
            case SettingsChange.Layout:
                _boxes.ApplyAllStyles();
                ApplyPreviewStyle();
                break;
            case SettingsChange.Sort:
                _boxes.RefreshAll();
                break;
            case SettingsChange.HideMode:
                if (_s.Transfers.ApplySuperHide(Config.HiddenItems, settings.SuperHide) > 0)
                {
                    _boxes.RefreshAll();
                }

                if (settings.HideOnDesktop && settings.HidePublicItems && !_appliedHidePublic)
                {
                    // Turned on now: offer to hide Public Desktop shortcuts that were only copied into boxes before.
                    _dispatcher.BeginInvoke(DispatcherPriority.Background, () => _boxes.OfferHidePublicCopies(Owner));
                }

                _appliedHidePublic = settings.HidePublicItems;
                break;
            case SettingsChange.Startup:
                ApplyStartupRegistration();
                break;
            case SettingsChange.DesktopMenu:
                ApplyDesktopMenuRegistration();
                break;
            case SettingsChange.FileDialogs:
                ApplyFileDialogAccess();
                break;
            case SettingsChange.Language when settings.Language != Loc.Culture.Name:
                ApplyLanguage();
                break;
            case SettingsChange.Hotkey:
                ApplyShortcuts();
                break;
        }

        _s.Saver.Request();
    }

    /// <summary>Switches every visible text to the chosen language without restarting.</summary>
    private void ApplyLanguage()
    {
        Loc.SetLanguage(Config.Settings.Language);
        Log.Info($"UI language: {Loc.Culture.Name}.");
        _boxes.ApplyAllStyles(); // re-reads tooltips and hints of the boxes
        _widgets?.ApplyAllStyles(); // dates, weather words
        _tray?.SetTooltip(Loc.T(Config.Settings.BoxesVisible ? "Tray_Tooltip" : "Tray_TooltipHidden"));
        ApplyDesktopMenuRegistration(); // menu text of the Desktop verb
        ApplyShortcuts(); // status texts
        _quickActions?.Close();

        // The Settings window is rebuilt in the new language at the same place and page. Deferred: this runs
        // inside the binding update of the language box of that very window.
        _dispatcher.BeginInvoke(DispatcherPriority.Background, ReopenSettings);
    }

    private void ReopenSettings()
    {
        if (_settingsWindow is not { } old)
        {
            return;
        }

        var page = old.ViewModel.SelectedPage;
        var placement = new Rect(old.Left, old.Top, old.Width, old.Height);
        var state = old.WindowState;
        old.Close();
        OpenSettings(page, placement, state);
    }

    /// <summary>Registers every global shortcut again (after a change, an import or a language switch).</summary>
    private void ApplyShortcuts()
    {
        if (_hotkeys is null)
        {
            return;
        }

        _hotkeys.ApplyAll();
        _boxes.HotkeyLabel = _hotkeys.Label(ShortcutActions.ToggleBoxes);
    }

    public string ShortcutStatus(string action) => _hotkeys?.Status(action) ?? string.Empty;

    public void SuspendShortcuts(bool suspended)
    {
        _hotkeys?.Suspend(suspended);
        if (!suspended && _hotkeys is not null)
        {
            _boxes.HotkeyLabel = _hotkeys.Label(ShortcutActions.ToggleBoxes);
        }
    }

    public IReadOnlyList<SnapshotInfo> ListSnapshots() => _backup.List();

    public void SaveSnapshot(string name) => _backup.SaveSnapshot(name);

    public void RestoreSnapshot(SnapshotInfo snapshot) => _backup.RestoreSnapshot(snapshot, Owner);

    public void DeleteSnapshot(SnapshotInfo snapshot) => _backup.DeleteSnapshot(snapshot, Owner);

    public void ExportConfiguration() => _backup.Export(Owner);

    public void ImportConfiguration() => _backup.Import(Owner);

    public void RestoreAllToDesktop() => _boxes.RestoreAllToDesktop(Owner);

    public void ShowAllHiddenIcons() => _boxes.ShowAllHidden(Owner);

    public void ApplyDefaultStyleToAllBoxes()
    {
        int own = Config.Boxes.Count(b => b.StyleOverride is not null);
        if (own > 0 && !MessageDialog.Confirm(Loc.T("ApplyAll_Title"), Loc.F("ApplyAll_Message", own), Loc.T("ApplyAll_Confirm"), owner: Owner))
        {
            return;
        }

        _boxes.ApplyStyleToAllBoxes(Config.DefaultStyle.Clone());
        _settingsWindow?.ViewModel.ShowInfo(Loc.T("ApplyAll_Done"));
    }

    public void BringBoxesOnScreen()
    {
        int moved = _boxes.BringAllOnScreen();
        _settingsWindow?.ViewModel.ShowInfo(Loc.F("Layout_BroughtOnScreen", moved));
    }

    public void OpenStorageFolder()
    {
        try
        {
            _s.Storage.EnsureRoot(Loc.T("Storage_Readme"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Storage folder unavailable.", ex);
        }

        ShellLauncher.OpenFolder(_s.Storage.RootPath);
    }

    public void OpenDataFolder() => ShellLauncher.OpenFolder(DataFolderPath);

    public void OpenLogFolder() => ShellLauncher.OpenFolder(_s.Environment.Paths.LogsDirectory);

    public void ResetEverything() => _backup.ResetEverything(Owner);

    public void RunOnboarding() => _dispatcher.BeginInvoke(DispatcherPriority.Background, ShowOnboarding);

    public HardwareProfile Hardware() => SystemVisuals.Hardware();

    public ResourceUsage CurrentUsage()
    {
        using var process = Process.GetCurrentProcess();
        return new ResourceUsage(SystemVisuals.ProcessPrivateMemory(), process.TotalProcessorTime, DateTime.Now - process.StartTime);
    }

    /// <summary>Versions and settings only: no file names, folder paths or user names.</summary>
    public string DiagnosticsReport()
    {
        var settings = Config.Settings;
        var hardware = SystemVisuals.Hardware();
        var graphics = _graphics ?? _boxes.Graphics;
        var usage = CurrentUsage();
        var text = new System.Text.StringBuilder();
        text.AppendLine($"Qesktop Easy {typeof(AppController).Assembly.GetName().Version?.ToString(3)}");
        text.AppendLine($"Windows {(SystemInfo.IsWindows11 ? "11" : "10")} build {SystemInfo.WindowsBuild}, {RuntimeInformation.OSArchitecture}; {RuntimeInformation.FrameworkDescription}");
        text.AppendLine($"Hardware: {hardware.LogicalProcessors} logical CPUs, {hardware.TotalMemoryBytes / 1073741824.0:0.0} GiB RAM, battery: {(hardware.HasBattery ? "yes" : "no")}");
        text.AppendLine($"Graphics: preset {settings.Graphics.Preset}, surface {graphics.Surface}, animations {(graphics.Animations ? "on" : "off")} ({graphics.Reason})");
        text.AppendLine($"Boxes: {Config.Boxes.Count}, hidden icons: {Config.HiddenItems.Count}, visible: {settings.BoxesVisible}");
        text.AppendLine($"Widgets: {string.Join(", ", Config.Widgets.GroupBy(w => w.Kind).Select(g => $"{g.Key}×{g.Count()}"))}; weather requests this session: {_weather?.RequestCount ?? 0}; reminders: {_widgetData?.Reminders.Reminders.Count ?? 0}");
        text.AppendLine($"Settings: language {settings.Language}, theme {settings.Theme}, hide-on-desktop {settings.HideOnDesktop}, start-with-Windows {settings.StartWithWindows}, desktop-menu {settings.DesktopContextMenu}");
        text.AppendLine($"Automation: suggestions {settings.SmartSuggestions} ({_automation?.Suggestions.OfferedCount ?? 0} offered), laptop mode {settings.LaptopMode} (active {_automation?.LaptopActive}), focus {_automation?.FocusActive}, profiles {settings.Profiles.Count}");
        text.AppendLine($"Shortcuts: {string.Join(", ", ShortcutActions.All.Select(a => $"{a}={ShortcutActions.Get(settings, a)}"))}");
        text.AppendLine($"Capture: Windows.Graphics.Capture {(_capture?.IsSupported == true ? "supported" : "not supported")}, screenshots {settings.ScreenshotFormat} " +
            $"({(settings.ScreenshotFolder.Length > 0 ? "own folder" : "default folder")}), recording limit {settings.RecordingLimitSeconds} s, {settings.RecordingFrameRate} fps, " +
            $"hardware encoder {settings.HardwareVideoEncoding}, ({(settings.VideoFolder.Length > 0 ? "own folder" : "default folder")}), no audio");
        text.AppendLine($"Updates: {(UpdateService.IsConfigured ? "GitHub Releases" : "not configured")}, check every 14 days {settings.CheckForUpdates}, last check {settings.LastUpdateCheck:yyyy-MM-dd}");
        text.AppendLine($"Process: {usage.PrivateMemoryBytes / 1048576.0:0.0} MB private, CPU {usage.CpuTime.TotalSeconds:0.0} s, up {usage.Uptime:d\\.hh\\:mm}, elevated: {SystemInfo.IsProcessElevated()}, sandbox: {_s.Environment.IsSandbox}");
        return text.ToString();
    }

    public bool CanUndoCleanup => _automation?.Cleanup.CanUndo == true;

    public void RunCleanup() => _automation?.Cleanup.Run(Owner);

    public void UndoCleanup() => _automation?.Cleanup.Undo(Owner);

    public IReadOnlyList<ProfileModel> Profiles
    {
        get
        {
            _automation?.EnsureProfiles();
            return Config.Settings.Profiles;
        }
    }

    public void SwitchProfile(string id) => _automation?.Switch(id);

    public void NewProfile() => _automation?.NewProfile(Owner);

    public void RenameProfile(string id) => _automation?.Rename(id, Owner);

    public void DeleteProfile(string id) => _automation?.Delete(id, Owner);

    public bool CaptureSupported => _capture?.IsSupported == true;

    public string ScreenshotFolderPath => _capture?.ScreenshotFolder ?? string.Empty;

    public string VideoFolderPath => _capture?.VideoFolder ?? string.Empty;

    public bool ChooseCaptureFolder(bool video)
    {
        var dialog = new OpenFolderDialog
        {
            Title = Loc.T(video ? "Capture_ChooseVideoFolder" : "Capture_ChooseScreenshotFolder"),
            InitialDirectory = video ? VideoFolderPath : ScreenshotFolderPath,
        };
        if (dialog.ShowDialog(Owner) != true || string.IsNullOrEmpty(dialog.FolderName))
        {
            return false;
        }

        if (video)
        {
            Config.Settings.VideoFolder = dialog.FolderName;
        }
        else
        {
            Config.Settings.ScreenshotFolder = dialog.FolderName;
        }

        _s.Saver.Request();
        return true;
    }

    public void OpenCaptureFolder(bool video)
    {
        if (video)
        {
            _capture?.OpenVideoFolder();
        }
        else
        {
            _capture?.OpenScreenshotFolder();
        }
    }

    public Task<string> TestVideoEncoderAsync() => _capture?.TestEncoderAsync() ?? Task.FromResult(string.Empty);

    public bool UpdatesConfigured => UpdateService.IsConfigured;

    public string UpdateStatus => _updates?.StatusText() ?? string.Empty;

    public async Task<string> CheckForUpdatesNowAsync()
    {
        if (_updates is null)
        {
            return string.Empty;
        }

        var result = await _updates.CheckAsync(manual: true);
        if (result == UpdateCheckResult.Available)
        {
            _updates.ShowWindow(Owner);
        }

        return result switch
        {
            UpdateCheckResult.UpToDate => Loc.F("Update_UpToDate", Core.Updates.UpdateCheck.Format(UpdateService.Current)),
            UpdateCheckResult.Failed => Loc.T("Update_CheckFailed"),
            _ => _updates.StatusText(),
        };
    }

    public bool IsInstalled => Setup.IsInstalled;

    public string InstallFolder => Setup.Layout().InstallDirectory;

    public void InstallToThisPc()
    {
        // A separate process installs: it asks this copy to quit, copies the files and starts the installed copy.
        try
        {
            Process.Start(new ProcessStartInfo(_s.ExePath, "--install") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Warn("Cannot start the installer.", ex);
        }
    }

    public bool CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException ex)
        {
            Log.Warn("Clipboard busy.", ex);
            return false;
        }
    }

    // ---- Settings application -------------------------------------------------------------

    private void AfterConfigReplaced()
    {
        _appliedTheme = Config.Settings.Theme;
        _appliedThumbnails = Config.Settings.ShowThumbnails;
        _widgets?.ReloadAll();
        ApplyShortcuts();
        ApplyStartupRegistration();
        ApplyDesktopMenuRegistration();
        _settingsWindow?.ViewModel.RefreshFromConfig();
        UpdateGraphics();
        ApplyPreviewStyle();
    }

    private void ApplyStartupRegistration()
    {
        if (_s.Environment.IsSandbox)
        {
            Log.Info($"Sandbox: start-with-Windows = {Config.Settings.StartWithWindows} (registry not touched).");
            return;
        }

        // Task Scheduler is slow-ish to talk to (COM), so this runs off the UI thread, one call at a time.
        bool enabled = Config.Settings.StartWithWindows;
        string exe = _s.ExePath;
        string description = Loc.T("Startup_TaskDescription");
        _startupRegistration = _startupRegistration.ContinueWith(_ => UpdateStartupEntries(enabled, exe, description), TaskScheduler.Default);
    }

    /// <summary>
    /// Start with Windows through a logon task (starts right at logon), falling back to the Run key (which
    /// Explorer works through after a delay, one program at a time) if the task cannot be registered.
    /// </summary>
    private static void UpdateStartupEntries(bool enabled, string exe, string description)
    {
        bool useTask = false;
        try
        {
            if (!enabled)
            {
                if (StartupTask.Delete())
                {
                    Log.Info("Start-with-Windows task removed.");
                }
            }
            else if (StartupTask.IsRegisteredFor(exe))
            {
                useTask = true;
            }
            else
            {
                StartupTask.Register(exe, description);
                useTask = StartupTask.IsRegisteredFor(exe);
                Log.Info(useTask ? "Start-with-Windows task registered (starts at logon)." : "Start-with-Windows task did not register; using the Run key.");
            }
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Log.Warn("Task Scheduler is unavailable; using the Run key for start-with-Windows.", ex);
        }

        try
        {
            // The Run key is only the fallback: with the task in place it would start a second, redundant copy.
            StartupRegistration.SetEnabled(enabled && !useTask, exe);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Warn("Could not update the startup entry.", ex);
        }
    }

    /// <summary>
    /// Box files live in a folder that is hidden on the Desktop, so Open/Save dialogs (web uploads included) could not
    /// reach them. The folder is pinned to Quick Access once; if the user unpins it by hand it is not pinned again.
    /// </summary>
    private void ApplyFileDialogAccess()
    {
        var settings = Config.Settings;
        string root = _s.Storage.RootPath;
        if (_s.Environment.IsSandbox)
        {
            Log.Info($"Sandbox: show boxes in file dialogs = {settings.ShowBoxesInFileDialogs} (Quick Access not touched).");
            return;
        }

        if (settings.ShowBoxesInFileDialogs)
        {
            if (string.Equals(settings.QuickAccessPinnedPath, root, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(root))
            {
                return;
            }

            settings.QuickAccessPinnedPath = root;
            _s.Saver.Request();
            _ = QuickAccess.PinAsync(root).ContinueWith(
                t => Log.Info(t.Result ? "Box folder pinned to Quick Access." : "Box folder could not be pinned to Quick Access."),
                TaskScheduler.Default);
        }
        else if (settings.QuickAccessPinnedPath is { } pinned)
        {
            settings.QuickAccessPinnedPath = null;
            _s.Saver.Request();
            _ = QuickAccess.UnpinAsync(pinned);
        }
    }

    private void ApplyDesktopMenuRegistration()
    {
        if (_s.Environment.IsSandbox)
        {
            Log.Info($"Sandbox: desktop menu = {Config.Settings.DesktopContextMenu} (registry not touched).");
            return;
        }

        try
        {
            if (Config.Settings.DesktopContextMenu)
            {
                DesktopMenuRegistration.Register(_s.ExePath, Loc.T("DesktopMenu_Text"));
            }
            else
            {
                DesktopMenuRegistration.Unregister();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Warn("Could not update the desktop context menu entry.", ex);
        }
    }

    /// <summary>With the "System" theme, follow Windows when its light/dark mode changes.</summary>
    private void SyncThemeWithWindows(bool force)
    {
        if (Config.Settings.Theme != ThemePreference.System)
        {
            return;
        }

        var wanted = ThemeInfo.Resolve(ThemePreference.System);
        if (force || Config.DefaultStyle.ColorTheme() != wanted)
        {
            Config.DefaultStyle.ApplyThemeColors(wanted);
            _s.Saver.Request();
        }
    }

    private int RecoverOrphanFolders()
    {
        IReadOnlyList<string> orphans;
        try
        {
            orphans = _s.Storage.FindOrphanFolders(Config.Boxes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Could not look for orphaned box folders.", ex);
            return 0;
        }

        var area = ScreenInfo.ToPixelRect(ScreenInfo.Primary().WorkArea);
        foreach (string folder in orphans)
        {
            string id = BoxModel.NewId();
            var existing = Config.Boxes.Select(b => b.Bounds).ToList();
            var model = new BoxModel
            {
                Id = id,
                Name = Loc.F("Box_RecoveredName", Path.GetFileName(folder)),
                FolderName = Path.GetFileName(folder),
                Bounds = LayoutMath.CascadePosition(existing, area, 360, 250, 24, 32),
                IsRecovered = true,
            };
            Config.Boxes.Add(model);
            Log.Warn($"Folder '{folder}' had items but no box; created recovery box {id}.");
        }

        return orphans.Count;
    }

    private void ReportStartupProblems(ConfigLoadResult load, int recovered, bool elevated)
    {
        var messages = new List<string>();
        if (load.Source is ConfigSource.Backup or ConfigSource.LastGood)
        {
            messages.Add(Loc.T("Startup_ConfigRecovered"));
        }
        else if (load.Source == ConfigSource.Defaults && !load.IsFirstRun)
        {
            messages.Add(Loc.T("Startup_ConfigReset"));
        }

        if (load.IsReadOnly)
        {
            messages.Add(Loc.T("Startup_ConfigNewer"));
        }

        if (recovered > 0)
        {
            messages.Add(Loc.F("Startup_Recovered", recovered));
        }

        if (elevated)
        {
            messages.Add(Loc.T("Startup_Elevated"));
        }

        if (_widgetData?.Recovered == true)
        {
            messages.Add(Loc.T("Startup_WidgetDataRecovered"));
        }

        if (messages.Count > 0)
        {
            _tray?.ShowNotification(Loc.T("App_Name"), string.Join(" ", messages), warning: true);
        }
    }

    /// <summary>
    /// First-run guide (also from Settings → Startup). Skipping, or closing the window, keeps what is shown:
    /// the suggested graphics level, the current theme and the pre-selected starter boxes.
    /// </summary>
    private void ShowOnboarding()
    {
        if (_onboarding || _disposed)
        {
            return;
        }

        _onboarding = true;
        try
        {
            var settings = Config.Settings;
            bool firstRun = !settings.FirstRunCompleted;
            var recommended = RecommendedGraphics().Preset;
            OnboardingViewModel vm;
            while (true)
            {
                vm = new OnboardingViewModel(
                    recommended, firstRun ? recommended : settings.Graphics.Preset, settings.Theme, settings.StartWithWindows,
                    settings.DesktopContextMenu, Config.Boxes.Count > 0, ShortcutText(ShortcutActions.ToggleBoxes), ShortcutText(ShortcutActions.QuickActions));
                var window = new OnboardingWindow(vm) { Owner = Owner };
                window.ShowDialog();
                if (vm.LanguageRequested is not { } language)
                {
                    break;
                }

                settings.Language = language; // shown again in the chosen language, from the first step
                ApplyLanguage();
            }

            settings.FirstRunCompleted = true;
            settings.Graphics.Preset = vm.Preset;
            settings.Theme = vm.Theme;
            settings.StartWithWindows = vm.StartWithWindows;
            settings.DesktopContextMenu = vm.DesktopMenu;
            OnSettingsChanged(SettingsChange.Appearance); // theme colours, if the theme changed
            UpdateGraphics();
            ApplyStartupRegistration();
            ApplyDesktopMenuRegistration();
            CreateStarterBoxes(vm.SelectedBoxNames());
            _settingsWindow?.ViewModel.RefreshFromConfig();
            _s.Saver.Flush();
            Log.Info($"Onboarding done: graphics {vm.Preset}, theme {vm.Theme}, {vm.SelectedBoxNames().Count} starter boxes, draw={vm.DrawAfter}.");
            if (vm.DrawAfter)
            {
                StartDraw();
            }
        }
        finally
        {
            _onboarding = false;
        }
    }

    /// <summary>Empty boxes in a row at the top right, so the existing Desktop icons stay visible.</summary>
    private void CreateStarterBoxes(IReadOnlyList<string> names)
    {
        if (names.Count == 0)
        {
            return;
        }

        var monitor = ScreenInfo.Primary();
        double scale = ScreenInfo.Scale(monitor.Dpi);
        var area = ScreenInfo.ToPixelRect(monitor.WorkArea);
        var positions = LayoutMath.StarterPositions(area, names.Count, ScreenInfo.ToPx(300, scale), ScreenInfo.ToPx(220, scale), ScreenInfo.ToPx(24, scale), ScreenInfo.ToPx(16, scale));
        for (int i = 0; i < names.Count; i++)
        {
            _boxes.CreateBox(bounds: positions[i], name: names[i], beginRename: false);
        }
    }

    /// <summary>
    /// The Quick Actions panel near the notification area (tray click or shortcut). A second click on the tray
    /// icon closes it again instead of re-opening it.
    /// </summary>
    private void ShowQuickActions()
    {
        if (_disposed || _onboarding)
        {
            return;
        }

        if (_quickActions is { } open)
        {
            open.Close();
            return;
        }

        if (DateTime.UtcNow - _quickActionsClosedAt < TimeSpan.FromMilliseconds(400))
        {
            return; // the click that closed the panel (it lost focus to the taskbar) must not re-open it
        }

        var window = new QuickActionsWindow(QuickActionItems());
        window.Closed += (_, _) =>
        {
            _quickActionsClosedAt = DateTime.UtcNow;
            if (_quickActions == window)
            {
                _quickActions = null;
            }
        };
        _quickActions = window;
        window.Show();
        window.Activate(); // asked for by the user (tray click or shortcut)
    }

    /// <summary>
    /// The file converter in one click (tray, Quick Actions, Ctrl+Alt+C, the Desktop widget, "--converter"). One window:
    /// asking again brings it to the front and adds the files.
    /// </summary>
    public void ShowConverter(IReadOnlyList<string> files)
    {
        if (_converter is null)
        {
            _converter = new Views.ConverterWindow(new ConverterViewModel());
            _converter.Closed += (_, _) => _converter = null;
            _converter.Show();
        }
        else if (_converter.WindowState == WindowState.Minimized)
        {
            _converter.WindowState = WindowState.Normal;
        }

        _converter.Activate();
        if (files.Count > 0)
        {
            _converter.ViewModel.AcceptFiles(files);
        }
    }

    /// <summary>Shows the calendar: the existing Calendar widget (Desktop shown if hidden), or a new one.</summary>
    private void ShowCalendar()
    {
        if (_widgets!.Entries.All(e => e.Model.Kind != WidgetKind.Calendar))
        {
            AddWidget(WidgetKind.Calendar);
            return;
        }

        if (!Config.Settings.BoxesVisible)
        {
            ToggleVisibility();
        }

        _widgets.RefreshCalendars();
    }

    private List<QuickActionItem> QuickActionItems()
    {
        bool visible = Config.Settings.BoxesVisible;
        bool focus = _automation?.FocusActive == true;
        bool recording = _capture?.IsRecording == true;
        string? Shortcut(string action) => _hotkeys?.Label(action) is { Length: > 0 } label ? label : null;
        return
        [
            new("new-box", Glyph(0xE710), Loc.T("QA_NewBox"), null, () => _boxes.CreateBox()),
            new("draw-box", Glyph(0xE70F), Loc.T("QA_DrawBox"), null, StartDraw),
            new("toggle-boxes", Glyph(visible ? 0xED1A : 0xE890), Loc.T(visible ? "QA_HideBoxes" : "QA_ShowBoxes"), Shortcut(ShortcutActions.ToggleBoxes), ToggleVisibility),
            new("launcher", Glyph(0xE721), Loc.T("QA_Launcher"), Shortcut(ShortcutActions.Launcher), () => _automation?.ShowLauncher()),
            new("converter", Glyph(0xE8AB), Loc.T("QA_Converter"), Shortcut(ShortcutActions.Converter), () => ShowConverter([])),
            new("calendar", Glyph(0xE787), Loc.T("QA_Calendar"), null, ShowCalendar),
            new("new-note", Glyph(0xE70B), Loc.T("QA_NewNote"), null, () => AddWidget(WidgetKind.Note)),
            new("new-reminder", Glyph(0xE823), Loc.T("QA_NewReminder"), null, NewReminder),
            new("focus", Glyph(0xE708), Loc.T(focus ? "QA_FocusOff" : "QA_Focus"), focus ? _automation!.FocusStatus : Shortcut(ShortcutActions.Focus),
                () => _automation?.ShowFocusMenu(DesktopLayer.GetCursorPosition())),
            new("cleanup", Glyph(0xEA99), Loc.T("QA_Cleanup"), Loc.T("QA_CleanupTip"), () => _automation?.Cleanup.Run(Owner)),
            new("profiles", Glyph(0xE716), Loc.T("QA_Profiles"), _automation?.ActiveProfileName is { Length: > 0 } p ? p : null,
                () => _automation?.ShowProfileMenu(DesktopLayer.GetCursorPosition(), Owner)),
            new("screenshot", Glyph(0xE722), Loc.T("QA_Screenshot"), Shortcut(ShortcutActions.Screenshot) ?? Loc.T("QA_ScreenshotTip"), () => _capture?.ScreenshotRegion()),
            new("record", Glyph(recording ? 0xE71A : 0xE714), Loc.T(recording ? "QA_RecordStop" : "QA_Record"), Shortcut(ShortcutActions.ScreenRecord) ?? Loc.T("QA_RecordTip"),
                () => _capture?.ToggleRecording(Owner)),
            new("save-layout", Glyph(0xE74E), Loc.T("QA_SaveLayout"), Loc.T("QA_SaveLayoutTip"), SaveLayoutWithNotification),
            new("open-folder", Glyph(0xE838), Loc.T("QA_OpenFolder"), null, OpenStorageFolder),
            new("settings", Glyph(0xE713), Loc.T("QA_Settings"), null, () => OpenSettings()),
        ];
    }

    private static string Glyph(int codePoint) => char.ConvertFromUtf32(codePoint);

    private void SaveLayoutWithNotification()
    {
        string name = Loc.F("Backup_DefaultSnapshotName", DateTime.Now);
        _backup.SaveSnapshot(name);
        _tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Backup_SnapshotSaved", name));
        _settingsWindow?.ViewModel.RefreshSnapshots();
    }

    // ---- System events --------------------------------------------------------------------

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        Log.Info("Display settings changed; re-fitting boxes.");
        _boxes.RepositionAll();
        _keeper?.Settle();
        UpdateGraphics(rebuildFrost: true); // monitors changed: the frosted backdrop is rebuilt (if used)
        _widgets?.RepositionAll();
    });

    /// <summary>Windows clock changed (time zone, synchronisation): reminders and clocks follow at once.</summary>
    private void OnTimeChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        _reminders?.Check();
        _calendar?.Check();
        _widgets?.TimeChanged();
    });

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange)
        {
            // Plugged in or unplugged: an event from Windows, never polled.
            _dispatcher.BeginInvoke(() => UpdateGraphics());
        }

        if (e.Mode == PowerModes.Resume)
        {
            _dispatcher.BeginInvoke(() =>
            {
                Log.Info("Resumed from sleep; refreshing.");
                _boxes.RepositionAll();
                _boxes.RefreshAll();
                _widgets?.RepositionAll();
                _widgets?.TimeChanged();
                _reminders?.Check(); // reminders due while asleep: announced as missed, once
                _calendar?.Check();
                _updates?.Resumed();
                _keeper?.Settle();
            });
        }
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e) => _dispatcher.Invoke(() =>
    {
        _s.Saver.Flush();
        _widgetData?.Flush();
    });

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            _dispatcher.BeginInvoke(() =>
            {
                _s.Accent = ThemeInfo.AccentColor();
                SyncThemeWithWindows(force: false);
                _boxes.ApplyAllStyles();
                _widgets?.ApplyAllStyles();
                UpdateGraphics(); // Windows transparency / animation effects may have been switched
            });
        }
        else if (e.Category == UserPreferenceCategory.Desktop)
        {
            _dispatcher.BeginInvoke(() => UpdateGraphics(rebuildFrost: true)); // the wallpaper may have changed
        }
    }

    // ---- Graphics presets -----------------------------------------------------------------

    /// <summary>
    /// Works out the effects to use from the preset, the reduce options and what Windows reports, and applies
    /// them. Called at startup and on events only (settings, power source, Windows effects, wallpaper, monitors).
    /// </summary>
    private void UpdateGraphics(bool rebuildFrost = false)
    {
        var options = Config.Settings.Graphics;
        var system = ReadSystemVisuals(frostAvailable: true);
        _automation?.UpdateLaptopMode(system.OnBattery);
        if (_automation?.LaptopActive == true)
        {
            // Laptop mode: the same light effects as on battery, whatever the reduce options say.
            options = options.Clone();
            options.ReduceEffectsOnBattery = true;
            system = system with { OnBattery = true };
        }

        bool wantsFrost = GraphicsPolicy.Resolve(options, system).Surface == BoxSurface.Frosted;
        if (wantsFrost && (rebuildFrost || !_frost.IsAvailable))
        {
            _frost.Rebuild(SystemVisuals.Wallpapers());
        }

        var effective = GraphicsPolicy.Resolve(options, system with { FrostAvailable = _frost.IsAvailable });
        if (effective == _graphics && !(rebuildFrost && wantsFrost))
        {
            return;
        }

        _graphics = effective;
        Log.Info($"Graphics: {options.Preset} → {effective.Surface}, animations {(effective.Animations ? "on" : "off")} ({effective.Reason}).");
        _boxes.ApplyGraphics(effective, effective.Surface == BoxSurface.Frosted ? _frost : null);
        _widgets?.ApplyGraphics(effective, effective.Surface == BoxSurface.Frosted ? _frost : null);
        ApplyPreviewStyle();
        _settingsWindow?.ViewModel.RefreshGraphicsStatus();
    }

    private static SystemVisualState ReadSystemVisuals(bool frostAvailable) =>
        new(SystemVisuals.PowerStatus().OnBattery, SystemVisuals.WindowsTransparencyEnabled(), SystemVisuals.WindowsAnimationsEnabled(), frostAvailable);

    /// <summary>The preview box in Settings shows the same effects as the real boxes.</summary>
    private void ApplyPreviewStyle()
    {
        if (_settingsWindow?.ViewModel.Preview is not { } preview)
        {
            return;
        }

        var graphics = _graphics ?? _boxes.Graphics;
        preview.ApplyStyle(Config.DefaultStyle, _s.Accent, Config.Settings.ShowShortcutArrows, graphics, graphics.Surface == BoxSurface.Frosted ? _frost : null);
        if (_frost.IsAvailable)
        {
            var screen = ScreenInfo.ToPixelRect(ScreenInfo.Primary().WorkArea);
            preview.UpdateFrost(new PixelRect(screen.X + screen.Width / 2 - 180, screen.Y + screen.Height / 2 - 100, 360, 200));
        }
    }

    public string GraphicsStatus
    {
        get
        {
            var g = _graphics ?? _boxes.Graphics;
            string surface = Loc.T("Graphics_Surface_" + g.Surface);
            string animations = Loc.T(g.Animations ? "Graphics_AnimationsOn" : "Graphics_AnimationsOff");
            var reasons = g.Reason.Split(',').Where(r => r != "preset").Select(r => Loc.T("Graphics_Reason_" + r)).ToList();
            return Loc.F("Graphics_Status", surface, animations) + (reasons.Count > 0 ? " " + string.Join(" ", reasons) : string.Empty);
        }
    }

    public GraphicsOptions RecommendedGraphics() =>
        GraphicsPolicy.RecommendedOptions(SystemVisuals.Hardware(), ReadSystemVisuals(frostAvailable: true));

    // ---- Helpers --------------------------------------------------------------------------

    /// <summary>The configured shortcut as text (empty when turned off), whether or not it could be registered.</summary>
    private string ShortcutText(string action)
    {
        var hotkey = ShortcutActions.Get(Config.Settings, action);
        return string.IsNullOrEmpty(hotkey.Key) ? string.Empty : hotkey.ToString();
    }

    private static PixelPoint CursorPoint()
    {
        var c = DesktopLayer.GetCursorPosition();
        return new PixelPoint(c.X, c.Y);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _trimmer?.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;

        if (_s is null)
        {
            return;
        }

        if (_keeper is { } keeper)
        {
            Log.Info($"Desktop layer: {keeper.ForegroundEventCount} foreground events, {keeper.ReorderEventCount} desktop reorders, {keeper.TimerTickCount} settle ticks, {keeper.CorrectionCount} corrections, {keeper.ThrottleCount} pauses.");
        }

        _capture?.Dispose(); // a running recording is finished first, so the video file is complete
        _quickActions?.Close();
        _settingsWindow?.Close();
        try
        {
            _startupRegistration.Wait(TimeSpan.FromSeconds(5)); // a just-changed startup setting must not be cut off
        }
        catch (AggregateException ex)
        {
            Log.Warn("Updating the startup entry failed.", ex);
        }

        _watcher?.Dispose();
        _keeper?.Dispose();
        _hotkeys?.Dispose();
        _reminders?.Dispose();
        _calendar?.Dispose();
        _converter?.Close();
        _updates?.Dispose();
        _automation?.Dispose();
        _widgets?.Dispose();
        _weather?.Dispose();
        _widgetData?.Dispose(); // writes pending note/reminder changes
        _tray?.Dispose();
        IconLoader.Destroy(_trayIconHandle);
        _boxes?.Dispose();
        _s.Saver.Flush();
        _s.Icons.Dispose();
        _s.Messages.Dispose();
        ShellLog.Sink = null;
        Log.Info("Qesktop Easy exited cleanly.");
    }
}
