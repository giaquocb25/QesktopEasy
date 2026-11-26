using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleFences.App.Localization;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.App.ViewModels;

public enum SettingsChange
{
    Appearance,
    Behavior,
    Hotkey,
    Layout,
    Startup,
    DesktopMenu,
    Sort,
    HideMode,
    Language,
    Graphics,

    /// <summary>Box folder in Quick Access (Open/Save dialogs).</summary>
    FileDialogs,

    /// <summary>Calendar faith, holiday announcements, default reminder lead time.</summary>
    Calendar,

    /// <summary>Weather place or temperature unit.</summary>
    Weather,

    /// <summary>Nothing to apply, only to save (e.g. whether the advanced pages are listed).</summary>
    Other,
}

/// <summary>Pages of the Settings window. Basic pages first; the advanced ones are listed only on request.</summary>
public enum SettingsPage
{
    Appearance,
    Boxes,
    Widgets,
    Shortcuts,
    Startup,
    Backup,
    Performance,
    Integration,
    Diagnostics,
    Data,
    Capture,
    Experimental,
}

public static class SettingsNavigation
{
    public static IReadOnlyList<SettingsPage> Basic { get; } =
        [SettingsPage.Appearance, SettingsPage.Boxes, SettingsPage.Widgets, SettingsPage.Capture, SettingsPage.Shortcuts, SettingsPage.Startup, SettingsPage.Backup];

    public static IReadOnlyList<SettingsPage> Advanced { get; } =
        [SettingsPage.Performance, SettingsPage.Integration, SettingsPage.Diagnostics, SettingsPage.Data, SettingsPage.Experimental];

    public static bool IsAdvanced(SettingsPage page) => Advanced.Contains(page);

    /// <summary>The page to show: an advanced page falls back to the first page while advanced pages are hidden.</summary>
    public static SettingsPage Visible(SettingsPage page, bool showAdvanced) =>
        !showAdvanced && IsAdvanced(page) ? SettingsPage.Appearance : page;
}

/// <summary>What this app uses right now, read on request (never polled).</summary>
public sealed record ResourceUsage(long PrivateMemoryBytes, TimeSpan CpuTime, TimeSpan Uptime);

/// <summary>Operations the Settings window needs from the application.</summary>
public interface ISettingsHost
{
    AppConfig Config { get; }

    string StorageFolderPath { get; }

    string DataFolderPath { get; }

    void OnSettingsChanged(SettingsChange change);

    /// <summary>User-facing status of one shortcut (works / off / taken by another program / poor choice).</summary>
    string ShortcutStatus(string action);

    /// <summary>While a shortcut is being recorded every global shortcut is released, so it can be pressed.</summary>
    void SuspendShortcuts(bool suspended);

    IReadOnlyList<SnapshotInfo> ListSnapshots();

    void SaveSnapshot(string name);

    void RestoreSnapshot(SnapshotInfo snapshot);

    void DeleteSnapshot(SnapshotInfo snapshot);

    void ExportConfiguration();

    void ImportConfiguration();

    void RestoreAllToDesktop();

    void ShowAllHiddenIcons();

    void ApplyDefaultStyleToAllBoxes();

    void BringBoxesOnScreen();

    void OpenStorageFolder();

    void OpenDataFolder();

    void OpenLogFolder();

    void ResetEverything();

    /// <summary>Shows the first-run guide again (after the Settings window).</summary>
    void RunOnboarding();

    /// <summary>Plain-language description of the effects in use (and why, e.g. on battery).</summary>
    string GraphicsStatus { get; }

    /// <summary>Suggested graphics options for this PC (hardware + Windows accessibility choices).</summary>
    GraphicsOptions RecommendedGraphics();

    HardwareProfile Hardware();

    ResourceUsage CurrentUsage();

    /// <summary>Technical summary for support (versions, settings, no personal data). Copied by the user.</summary>
    string DiagnosticsReport();

    /// <summary>Puts the text on the clipboard; false when the clipboard is busy.</summary>
    bool CopyToClipboard(string text);

    void AddWidget(Core.Widgets.WidgetKind kind);

    /// <summary>Opens the place picker; true when a place was chosen (it is then used by every weather widget).</summary>
    bool ChooseWeatherPlace();

    bool CanUndoCleanup { get; }

    void RunCleanup();

    void UndoCleanup();

    /// <summary>The profiles (the three ready-made ones are created on first use).</summary>
    IReadOnlyList<Core.Automation.ProfileModel> Profiles { get; }

    void SwitchProfile(string id);

    void NewProfile();

    void RenameProfile(string id);

    void DeleteProfile(string id);

    /// <summary>Windows.Graphics.Capture works on this PC (screenshots and recording).</summary>
    bool CaptureSupported { get; }

    string ScreenshotFolderPath { get; }

    string VideoFolderPath { get; }

    /// <summary>Opens a folder picker; true when a folder was chosen (and saved).</summary>
    bool ChooseCaptureFolder(bool video);

    void OpenCaptureFolder(bool video);

    /// <summary>Encodes 2 seconds of generated frames (nothing is captured); a sentence for the user.</summary>
    Task<string> TestVideoEncoderAsync();

    /// <summary>This copy runs from the per-user program folder (it can be removed in Windows Settings → Apps).</summary>
    bool IsInstalled { get; }

    string InstallFolder { get; }

    /// <summary>Starts the installer (it closes this copy, copies the app and starts the installed one).</summary>
    void InstallToThisPc();

    /// <summary>An update source (GitHub repository) is built into this version.</summary>
    bool UpdatesConfigured { get; }

    string UpdateStatus { get; }

    /// <summary>Checks GitHub now (opens the update window when there is a new version); a sentence for the user.</summary>
    Task<string> CheckForUpdatesNowAsync();
}

/// <summary>One profile in the Backup page.</summary>
public sealed record ProfileRow(string Id, string Name, bool IsActive);

public sealed record Option<T>(T Value, string Label);

public sealed class SnapshotItemViewModel
{
    public SnapshotItemViewModel(SnapshotInfo info)
    {
        Info = info;
    }

    public SnapshotInfo Info { get; }

    public string Name => string.IsNullOrWhiteSpace(Info.Name) ? Loc.T("Backup_UnnamedSnapshot") : Info.Name;

    public string Details => Loc.F("Backup_SnapshotDetails", Info.CreatedAt.LocalDateTime.ToString("dd/MM/yyyy HH:mm"), Info.BoxCount, Loc.T("SnapshotKind_" + Info.Kind));
}

/// <summary>One row of the Shortcuts page.</summary>
public sealed partial class ShortcutRowViewModel : ObservableObject
{
    public ShortcutRowViewModel(string action)
    {
        Action = action;
        Title = Loc.T("Shortcut_" + Key(action));
        Description = Loc.T("Shortcut_" + Key(action) + "Desc");
    }

    public string Action { get; }

    public string Title { get; }

    public string Description { get; }

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    /// <summary>"toggle-boxes" → "ToggleBoxes" (resource key part).</summary>
    public static string Key(string action) =>
        string.Concat(action.Split('-').Select(part => part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..]));
}

/// <summary>State of the Settings window. Every change is applied immediately and saved (debounced).</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsHost _host;
    private readonly DispatcherTimer _infoTimer;
    private Action? _undo;

    [ObservableProperty]
    private SettingsPage _selectedPage;

    [ObservableProperty]
    private string _newSnapshotName = string.Empty;

    [ObservableProperty]
    private string _infoMessage = string.Empty;

    [ObservableProperty]
    private bool _canUndo;

    [ObservableProperty]
    private string _usageText = string.Empty;

    public SettingsViewModel(ISettingsHost host, BoxViewModel preview)
    {
        _host = host;
        Preview = preview;
        DefaultStyle = new StyleViewModel(host.Config.DefaultStyle);
        DefaultStyle.Changed += (_, _) => _host.OnSettingsChanged(SettingsChange.Appearance);
        Shortcuts = ShortcutActions.All.Select(a => new ShortcutRowViewModel(a)).ToList();
        _updateStatusText = host.UpdateStatus;
        _infoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _infoTimer.Tick += (_, _) => DismissInfo();
        RefreshShortcuts();
        RefreshSnapshots();
    }

    public GlobalSettings Settings => _host.Config.Settings;

    public StyleViewModel DefaultStyle { get; }

    public BoxViewModel Preview { get; }

    public ObservableCollection<SnapshotItemViewModel> Snapshots { get; } = [];

    public IReadOnlyList<ShortcutRowViewModel> Shortcuts { get; }

    public string StorageFolderPath => _host.StorageFolderPath;

    public string DataFolderPath => _host.DataFolderPath;

    public IReadOnlyList<Option<ThemePreference>> ThemeOptions { get; } =
    [
        new(ThemePreference.Dark, Loc.T("Theme_Dark")),
        new(ThemePreference.Light, Loc.T("Theme_Light")),
        new(ThemePreference.System, Loc.T("Theme_System")),
    ];

    public IReadOnlyList<Option<bool>> OpenOptions { get; } =
    [
        new(false, Loc.T("Behavior_OpenDoubleClick")),
        new(true, Loc.T("Behavior_OpenSingleClick")),
    ];

    public IReadOnlyList<Option<TitleDoubleClickAction>> TitleDoubleClickOptions { get; } =
    [
        new(TitleDoubleClickAction.Collapse, Loc.T("Behavior_TitleDblCollapse")),
        new(TitleDoubleClickAction.Rename, Loc.T("Behavior_TitleDblRename")),
        new(TitleDoubleClickAction.None, Loc.T("Behavior_TitleDblNone")),
    ];

    public IReadOnlyList<Option<DesktopDropAction>> DropOptions { get; } =
    [
        new(DesktopDropAction.Move, Loc.T("Behavior_DropMove")),
        new(DesktopDropAction.Shortcut, Loc.T("Behavior_DropShortcut")),
    ];

    public IReadOnlyList<Option<SortField>> SortOptions { get; } =
    [
        new(SortField.Name, Loc.T("Sort_Name")),
        new(SortField.Type, Loc.T("Sort_Type")),
        new(SortField.DateModified, Loc.T("Sort_Date")),
    ];

    /// <summary>Each language is listed in its own language, so it can be found whatever the current one is.</summary>
    public IReadOnlyList<Option<string>> LanguageOptions { get; } =
        Loc.Languages.Select(l => new Option<string>(l.Code, l.NativeName)).ToList();

    // ---- Navigation --------------------------------------------------------------------

    public bool ShowAdvanced
    {
        get => Settings.ShowAdvancedSettings;
        set
        {
            if (value == Settings.ShowAdvancedSettings)
            {
                return;
            }

            Settings.ShowAdvancedSettings = value;
            OnPropertyChanged();
            _host.OnSettingsChanged(SettingsChange.Other);
            SelectedPage = SettingsNavigation.Visible(SelectedPage, value);
        }
    }

    partial void OnSelectedPageChanged(SettingsPage value)
    {
        if (value == SettingsPage.Performance)
        {
            RefreshUsage(); // read once when the page is opened (and on request), never on a timer
        }
        else if (value is SettingsPage.Backup or SettingsPage.Boxes)
        {
            RefreshAutomation(); // profiles are created the first time they are looked at
        }
    }

    // ---- Appearance --------------------------------------------------------------------

    public string Language
    {
        get => Settings.Language;
        set => Update(value, Settings.Language, v => Settings.Language = v, SettingsChange.Language);
    }

    public GraphicsPreset GraphicsPreset
    {
        get => Settings.Graphics.Preset;
        set => Update(value, Settings.Graphics.Preset, v => Settings.Graphics.Preset = v, SettingsChange.Graphics);
    }

    public bool ReduceAnimations
    {
        get => Settings.Graphics.ReduceAnimations;
        set => Update(value, Settings.Graphics.ReduceAnimations, v => Settings.Graphics.ReduceAnimations = v, SettingsChange.Graphics);
    }

    public bool ReduceTransparency
    {
        get => Settings.Graphics.ReduceTransparency;
        set => Update(value, Settings.Graphics.ReduceTransparency, v => Settings.Graphics.ReduceTransparency = v, SettingsChange.Graphics);
    }

    public bool ReduceEffectsOnBattery
    {
        get => Settings.Graphics.ReduceEffectsOnBattery;
        set => Update(value, Settings.Graphics.ReduceEffectsOnBattery, v => Settings.Graphics.ReduceEffectsOnBattery = v, SettingsChange.Graphics);
    }

    public string GraphicsStatus => _host.GraphicsStatus;

    public string GraphicsPresetDescription => Loc.T("Graphics_" + Settings.Graphics.Preset + "Desc");

    public void RefreshGraphicsStatus()
    {
        OnPropertyChanged(nameof(GraphicsStatus));
        OnPropertyChanged(nameof(GraphicsPresetDescription));
        OnPropertyChanged(nameof(RecommendedText));
    }

    [RelayCommand]
    private void UseRecommendedGraphics()
    {
        var before = Settings.Graphics.Clone();
        var recommended = _host.RecommendedGraphics();
        Settings.Graphics = recommended;
        _host.OnSettingsChanged(SettingsChange.Graphics);
        OnPropertyChanged(string.Empty);
        OfferUndo(Loc.F("Graphics_RecommendedApplied", Loc.T("Graphics_" + recommended.Preset)), () =>
        {
            Settings.Graphics = before;
            _host.OnSettingsChanged(SettingsChange.Graphics);
            OnPropertyChanged(string.Empty);
        });
    }

    public ThemePreference Theme
    {
        get => Settings.Theme;
        set => Update(value, Settings.Theme, v => Settings.Theme = v, SettingsChange.Appearance, reloadStyle: true);
    }

    public bool ShowShortcutArrows
    {
        get => Settings.ShowShortcutArrows;
        set => Update(value, Settings.ShowShortcutArrows, v => Settings.ShowShortcutArrows = v, SettingsChange.Appearance);
    }

    public bool ShowThumbnails
    {
        get => Settings.ShowThumbnails;
        set => Update(value, Settings.ShowThumbnails, v => Settings.ShowThumbnails = v, SettingsChange.Appearance);
    }

    // ---- Boxes -------------------------------------------------------------------------

    public bool OpenWithSingleClick
    {
        get => Settings.OpenWithSingleClick;
        set => Update(value, Settings.OpenWithSingleClick, v => Settings.OpenWithSingleClick = v, SettingsChange.Behavior);
    }

    public TitleDoubleClickAction TitleDoubleClick
    {
        get => Settings.TitleDoubleClick;
        set => Update(value, Settings.TitleDoubleClick, v => Settings.TitleDoubleClick = v, SettingsChange.Behavior);
    }

    public bool ExpandCollapsedOnHover
    {
        get => Settings.ExpandCollapsedOnHover;
        set => Update(value, Settings.ExpandCollapsedOnHover, v => Settings.ExpandCollapsedOnHover = v, SettingsChange.Behavior);
    }

    public DesktopDropAction DesktopDropAction
    {
        get => Settings.DesktopDropAction;
        set => Update(value, Settings.DesktopDropAction, v => Settings.DesktopDropAction = v, SettingsChange.Behavior);
    }

    /// <summary>Keep Desktop items in place and only hide their icons (instead of moving the files).</summary>
    public bool HideOnDesktop
    {
        get => Settings.HideOnDesktop;
        set
        {
            Update(value, Settings.HideOnDesktop, v => Settings.HideOnDesktop = v, SettingsChange.Behavior);
            OnPropertyChanged(nameof(ShowHiddenItemsWarning));
        }
    }

    public double ConfirmBulkThreshold
    {
        get => Settings.ConfirmBulkThreshold;
        set => Update((int)Math.Clamp(Math.Round(value), 1, 100), Settings.ConfirmBulkThreshold, v => Settings.ConfirmBulkThreshold = v, SettingsChange.Behavior);
    }

    public SortField DefaultSortField
    {
        get => Settings.DefaultSort.Field;
        set => Update(value, Settings.DefaultSort.Field, v => Settings.DefaultSort.Field = v, SettingsChange.Sort);
    }

    public bool DefaultSortDescending
    {
        get => Settings.DefaultSort.Descending;
        set => Update(value, Settings.DefaultSort.Descending, v => Settings.DefaultSort.Descending = v, SettingsChange.Sort);
    }

    public bool SnapToGrid
    {
        get => Settings.SnapToGrid;
        set => Update(value, Settings.SnapToGrid, v => Settings.SnapToGrid = v, SettingsChange.Layout);
    }

    public double GridSize
    {
        get => Settings.GridSize;
        set => Update((int)Math.Clamp(Math.Round(value), 4, 64), Settings.GridSize, v => Settings.GridSize = v, SettingsChange.Layout);
    }

    public bool SnapToEdges
    {
        get => Settings.SnapToEdges;
        set => Update(value, Settings.SnapToEdges, v => Settings.SnapToEdges = v, SettingsChange.Layout);
    }

    public double SnapDistance
    {
        get => Settings.SnapDistance;
        set => Update((int)Math.Clamp(Math.Round(value), 0, 48), Settings.SnapDistance, v => Settings.SnapDistance = v, SettingsChange.Layout);
    }

    // ---- Widgets -------------------------------------------------------------------------

    public string WidgetCountText => Loc.F("Widgets_Count", _host.Config.Widgets.Count);

    public string WeatherPlaceText => Settings.WeatherPlace?.Name ?? Loc.T("Widgets_WeatherPlaceNone");

    // ---- Calendar ------------------------------------------------------------------------------

    public IReadOnlyList<Option<Core.Calendar.Faith>> FaithOptions { get; } = Enum.GetValues<Core.Calendar.Faith>()
        .Select(f => new Option<Core.Calendar.Faith>(f, Loc.T("Calendar_Faith_" + f))).ToList();

    /// <summary>Solar only + Christian feasts, or solar + lunar + the faith's days. Vietnamese holidays for everyone.</summary>
    public Core.Calendar.Faith CalendarFaith
    {
        get => Settings.CalendarFaith;
        set
        {
            Update(value, Settings.CalendarFaith, v => Settings.CalendarFaith = v, SettingsChange.Calendar);
            OnPropertyChanged(nameof(CalendarFaithDescription));
        }
    }

    public string CalendarFaithDescription => Loc.T("Calendar_FaithDesc_" + Settings.CalendarFaith);

    public bool CalendarAnnouncements
    {
        get => Settings.CalendarAnnouncements;
        set => Update(value, Settings.CalendarAnnouncements, v => Settings.CalendarAnnouncements = v, SettingsChange.Calendar);
    }

    public IReadOnlyList<Option<int>> LeadOptions { get; } = Core.Widgets.ReminderModel.LeadChoices
        .Select(m => new Option<int>(m, Views.ReminderEditorWindow.LeadLabel(m))).ToList();

    public int DefaultReminderLeadMinutes
    {
        get => Settings.DefaultReminderLeadMinutes;
        set => Update(value, Settings.DefaultReminderLeadMinutes, v => Settings.DefaultReminderLeadMinutes = v, SettingsChange.Other);
    }

    public Core.Widgets.TemperatureUnit TemperatureUnit
    {
        get => Settings.TemperatureUnit;
        set => Update(value, Settings.TemperatureUnit, v => Settings.TemperatureUnit = v, SettingsChange.Weather);
    }

    /// <summary>"Clock", "Weather", "Note" or "Reminders".</summary>
    [RelayCommand]
    private void AddWidget(string kind)
    {
        if (Enum.TryParse<Core.Widgets.WidgetKind>(kind, out var widgetKind))
        {
            _host.AddWidget(widgetKind);
            RefreshWidgets();
        }
    }

    [RelayCommand]
    private void ChooseWeatherPlace()
    {
        if (_host.ChooseWeatherPlace())
        {
            RefreshWidgets();
        }
    }

    public void RefreshWidgets()
    {
        OnPropertyChanged(nameof(WidgetCountText));
        OnPropertyChanged(nameof(WeatherPlaceText));
        OnPropertyChanged(nameof(TemperatureUnit));
    }

    // ---- Automation ----------------------------------------------------------------------

    public bool SmartSuggestions
    {
        get => Settings.SmartSuggestions;
        set => Update(value, Settings.SmartSuggestions, v => Settings.SmartSuggestions = v, SettingsChange.Behavior);
    }

    public LaptopMode LaptopMode
    {
        get => Settings.LaptopMode;
        set => Update(value, Settings.LaptopMode, v => Settings.LaptopMode = v, SettingsChange.Graphics);
    }

    public IReadOnlyList<Option<LaptopMode>> LaptopModeOptions { get; } =
    [
        new(LaptopMode.Auto, Loc.T("Laptop_Auto")),
        new(LaptopMode.On, Loc.T("Laptop_On")),
        new(LaptopMode.Off, Loc.T("Laptop_Off")),
    ];

    public bool CanUndoCleanup => _host.CanUndoCleanup;

    public ObservableCollection<ProfileRow> ProfileRows { get; } = [];

    [RelayCommand]
    private void RunCleanup()
    {
        _host.RunCleanup();
        RefreshAutomation();
    }

    [RelayCommand]
    private void UndoCleanup()
    {
        _host.UndoCleanup();
        RefreshAutomation();
    }

    [RelayCommand]
    private void SwitchProfile(string id)
    {
        _host.SwitchProfile(id);
        RefreshAutomation();
    }

    [RelayCommand]
    private void NewProfile()
    {
        _host.NewProfile();
        RefreshAutomation();
    }

    [RelayCommand]
    private void RenameProfile(string id)
    {
        _host.RenameProfile(id);
        RefreshAutomation();
    }

    [RelayCommand]
    private void DeleteProfile(string id)
    {
        _host.DeleteProfile(id);
        RefreshAutomation();
    }

    public void RefreshAutomation()
    {
        ProfileRows.Clear();
        foreach (var profile in _host.Profiles)
        {
            ProfileRows.Add(new ProfileRow(profile.Id, profile.Name, profile.Id == Settings.ActiveProfileId));
        }

        OnPropertyChanged(nameof(CanUndoCleanup));
    }

    // ---- Installation (Startup page) -------------------------------------------------------

    public bool CanInstall => !_host.IsInstalled;

    public string InstallStatusText => _host.IsInstalled
        ? Loc.F("Startup_Installed", _host.InstallFolder)
        : Loc.F("Startup_InstallDesc", _host.InstallFolder);

    [RelayCommand]
    private void InstallToThisPc() => _host.InstallToThisPc();

    // ---- Updates (Startup page) ------------------------------------------------------------

    public bool UpdatesConfigured => _host.UpdatesConfigured;

    public bool CheckForUpdates
    {
        get => Settings.CheckForUpdates;
        set => Update(value, Settings.CheckForUpdates, v => Settings.CheckForUpdates = v, SettingsChange.Other);
    }

    [ObservableProperty]
    private string _updateStatusText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckUpdatesNowCommand))]
    private bool _isCheckingUpdates;

    private bool CanCheckUpdatesNow() => !IsCheckingUpdates && _host.UpdatesConfigured;

    [RelayCommand(CanExecute = nameof(CanCheckUpdatesNow))]
    private async Task CheckUpdatesNow()
    {
        IsCheckingUpdates = true;
        UpdateStatusText = Loc.T("Update_Checking");
        try
        {
            UpdateStatusText = await _host.CheckForUpdatesNowAsync();
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public void RefreshUpdates()
    {
        if (!IsCheckingUpdates)
        {
            UpdateStatusText = _host.UpdateStatus;
        }
    }

    /// <summary>"Qesktop Easy 0.9.0 · GQ · Product by Opus 5.5" (Settings footer).</summary>
    public string CreditText => Loc.F("About_Credit", typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3));

    // ---- Screenshot and recording ----------------------------------------------------------

    public string CaptureSupportText => Loc.T(_host.CaptureSupported ? "Capture_SupportedText" : "Capture_NotSupported");

    public string ScreenshotFolderPath => _host.ScreenshotFolderPath;

    public string VideoFolderPath => _host.VideoFolderPath;

    public bool HasCustomCaptureFolders => Settings.ScreenshotFolder.Length > 0 || Settings.VideoFolder.Length > 0;

    public Core.Capture.ScreenshotFormat ScreenshotFormat
    {
        get => Settings.ScreenshotFormat;
        set => Update(value, Settings.ScreenshotFormat, v => Settings.ScreenshotFormat = v, SettingsChange.Other);
    }

    public IReadOnlyList<Option<Core.Capture.ScreenshotFormat>> ScreenshotFormatOptions { get; } =
    [
        new(Core.Capture.ScreenshotFormat.Png, Loc.T("Capture_FormatPng")),
        new(Core.Capture.ScreenshotFormat.Jpeg, Loc.T("Capture_FormatJpeg")),
    ];

    public bool ScreenshotToClipboard
    {
        get => Settings.ScreenshotToClipboard;
        set => Update(value, Settings.ScreenshotToClipboard, v => Settings.ScreenshotToClipboard = v, SettingsChange.Other);
    }

    public bool TimestampFileNames
    {
        get => Settings.TimestampFileNames;
        set => Update(value, Settings.TimestampFileNames, v => Settings.TimestampFileNames = v, SettingsChange.Other);
    }

    public int RecordingLimitSeconds
    {
        get => Settings.RecordingLimitSeconds;
        set => Update(Core.Capture.CaptureMath.NormalizeLimit(value), Settings.RecordingLimitSeconds, v => Settings.RecordingLimitSeconds = v, SettingsChange.Other);
    }

    public IReadOnlyList<Option<int>> RecordingLimitOptions { get; } = Core.Capture.CaptureMath.RecordingLimits
        .Select(s => new Option<int>(s, s < 60 ? Loc.F("Record_LimitSeconds", s) : Loc.F("Record_LimitMinutes", s / 60)))
        .ToList();

    public bool RecordCursor
    {
        get => Settings.RecordCursor;
        set => Update(value, Settings.RecordCursor, v => Settings.RecordCursor = v, SettingsChange.Other);
    }

    public int RecordingFrameRate
    {
        get => Settings.RecordingFrameRate;
        set => Update(Core.Capture.CaptureMath.NormalizeFrameRate(value), Settings.RecordingFrameRate, v => Settings.RecordingFrameRate = v, SettingsChange.Other);
    }

    public IReadOnlyList<Option<int>> FrameRateOptions { get; } =
    [
        new(30, Loc.T("Experimental_Fps30")),
        new(15, Loc.T("Experimental_Fps15")),
    ];

    public bool HardwareVideoEncoding
    {
        get => Settings.HardwareVideoEncoding;
        set => Update(value, Settings.HardwareVideoEncoding, v => Settings.HardwareVideoEncoding = v, SettingsChange.Other);
    }

    [ObservableProperty]
    private string _encoderTestStatus = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestEncoderCommand))]
    private bool _isTestingEncoder;

    [RelayCommand]
    private void ChooseScreenshotFolder()
    {
        if (_host.ChooseCaptureFolder(video: false))
        {
            RefreshCapture();
        }
    }

    [RelayCommand]
    private void ChooseVideoFolder()
    {
        if (_host.ChooseCaptureFolder(video: true))
        {
            RefreshCapture();
        }
    }

    [RelayCommand]
    private void OpenScreenshotFolder() => _host.OpenCaptureFolder(video: false);

    [RelayCommand]
    private void OpenVideoFolder() => _host.OpenCaptureFolder(video: true);

    [RelayCommand]
    private void UseDefaultCaptureFolders()
    {
        Settings.ScreenshotFolder = string.Empty;
        Settings.VideoFolder = string.Empty;
        _host.OnSettingsChanged(SettingsChange.Other);
        RefreshCapture();
    }

    private bool CanTestEncoder() => !IsTestingEncoder;

    [RelayCommand(CanExecute = nameof(CanTestEncoder))]
    private async Task TestEncoder()
    {
        IsTestingEncoder = true;
        EncoderTestStatus = Loc.T("Experimental_EncoderTesting");
        try
        {
            EncoderTestStatus = await _host.TestVideoEncoderAsync();
        }
        finally
        {
            IsTestingEncoder = false;
        }
    }

    public void RefreshCapture()
    {
        OnPropertyChanged(nameof(ScreenshotFolderPath));
        OnPropertyChanged(nameof(VideoFolderPath));
        OnPropertyChanged(nameof(HasCustomCaptureFolders));
        OnPropertyChanged(nameof(ScreenshotFormat));
        OnPropertyChanged(nameof(ScreenshotToClipboard));
        OnPropertyChanged(nameof(TimestampFileNames));
        OnPropertyChanged(nameof(RecordingLimitSeconds));
        OnPropertyChanged(nameof(RecordCursor));
        OnPropertyChanged(nameof(RecordingFrameRate));
        OnPropertyChanged(nameof(HardwareVideoEncoding));
    }

    // ---- Desktop integration (advanced) ------------------------------------------------

    /// <summary>Also set the System attribute so hidden icons stay hidden when Explorer shows hidden items.</summary>
    public bool SuperHide
    {
        get => Settings.SuperHide;
        set
        {
            Update(value, Settings.SuperHide, v => Settings.SuperHide = v, SettingsChange.HideMode);
            OnPropertyChanged(nameof(ShowHiddenItemsWarning));
        }
    }

    /// <summary>Box folder pinned to Quick Access, so box files can be picked in Open/Save dialogs.</summary>
    public bool ShowBoxesInFileDialogs
    {
        get => Settings.ShowBoxesInFileDialogs;
        set => Update(value, Settings.ShowBoxesInFileDialogs, v => Settings.ShowBoxesInFileDialogs = v, SettingsChange.FileDialogs);
    }

    /// <summary>Also hide Public Desktop items (administrator approval each time).</summary>
    public bool HidePublicItems
    {
        get => Settings.HidePublicItems;
        set => Update(value, Settings.HidePublicItems, v => Settings.HidePublicItems = v, SettingsChange.HideMode);
    }

    /// <summary>Read when Settings opens: Explorer shows hidden items, so hidden icons would still appear (dimmed).</summary>
    public bool ExplorerShowsHiddenItems { get; } = Shell.SystemInfo.ExplorerShowsHiddenItems();

    public bool ShowHiddenItemsWarning => HideOnDesktop && ExplorerShowsHiddenItems && !SuperHide;

    public bool DesktopContextMenu
    {
        get => Settings.DesktopContextMenu;
        set => Update(value, Settings.DesktopContextMenu, v => Settings.DesktopContextMenu = v, SettingsChange.DesktopMenu);
    }

    // ---- Startup & Backup --------------------------------------------------------------

    public bool StartWithWindows
    {
        get => Settings.StartWithWindows;
        set => Update(value, Settings.StartWithWindows, v => Settings.StartWithWindows = v, SettingsChange.Startup);
    }

    public bool AutoSnapshotDaily
    {
        get => Settings.AutoSnapshotDaily;
        set => Update(value, Settings.AutoSnapshotDaily, v => Settings.AutoSnapshotDaily = v, SettingsChange.Startup);
    }

    public double MaxAutoSnapshots
    {
        get => Settings.MaxAutoSnapshots;
        set => Update((int)Math.Clamp(Math.Round(value), 1, 100), Settings.MaxAutoSnapshots, v => Settings.MaxAutoSnapshots = v, SettingsChange.Startup);
    }

    // ---- Shortcuts ---------------------------------------------------------------------

    /// <summary>
    /// Sets one shortcut. A combination already used by another action is refused (it could not work twice);
    /// other poor choices are allowed with a warning in the status line.
    /// </summary>
    public void SetShortcut(string action, HotkeySetting hotkey)
    {
        var previous = ShortcutActions.Get(Settings, action).Clone();
        if (previous.ToString() == hotkey.ToString())
        {
            return;
        }

        var other = ShortcutActions.All.FirstOrDefault(a => a != action && HotkeyConflicts.Check(hotkey, [ShortcutActions.Get(Settings, a)]) == HotkeyConflict.Duplicate);
        if (other is not null)
        {
            ShowInfo(Loc.F("Hotkey_DuplicateRejected", hotkey, Loc.T("Shortcut_" + ShortcutRowViewModel.Key(other))));
            return;
        }

        ShortcutActions.Set(Settings, action, hotkey);
        _host.OnSettingsChanged(SettingsChange.Hotkey);
        RefreshShortcuts();
        OfferUndo(Loc.T("Behavior_HotkeyChanged"), () => SetShortcut(action, previous));
    }

    public void SuspendShortcuts(bool suspended)
    {
        _host.SuspendShortcuts(suspended);
        if (!suspended)
        {
            RefreshShortcuts();
        }
    }

    public void RefreshShortcuts()
    {
        foreach (var row in Shortcuts)
        {
            var hotkey = ShortcutActions.Get(Settings, row.Action);
            row.Text = hotkey.Key.Length == 0 ? Loc.T("Behavior_HotkeyNone") : hotkey.ToString();
            row.Status = _host.ShortcutStatus(row.Action);
        }
    }

    // ---- Performance & diagnostics (advanced) ------------------------------------------

    public string HardwareText
    {
        get
        {
            var hardware = _host.Hardware();
            double gib = hardware.TotalMemoryBytes / (1024.0 * 1024 * 1024);
            return Loc.F("Performance_Hardware", hardware.LogicalProcessors, gib, Loc.T(hardware.HasBattery ? "Performance_Laptop" : "Performance_Desktop"));
        }
    }

    public string RecommendedText => Loc.F("Performance_Recommended", Loc.T("Graphics_" + _host.RecommendedGraphics().Preset));

    public string VersionText => Loc.F("Diagnostics_Version", typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3));

    public string WindowsText => Loc.F("Diagnostics_Windows", Shell.SystemInfo.IsWindows11 ? "11" : "10", Shell.SystemInfo.WindowsBuild);

    [RelayCommand]
    private void RefreshUsage()
    {
        var usage = _host.CurrentUsage();
        UsageText = Loc.F("Performance_Usage", usage.PrivateMemoryBytes / (1024.0 * 1024), usage.CpuTime.TotalSeconds, FormatDuration(usage.Uptime));
    }

    [RelayCommand]
    private void CopyDiagnostics() =>
        ShowInfo(Loc.T(_host.CopyToClipboard(_host.DiagnosticsReport()) ? "Diagnostics_Copied" : "Diagnostics_CopyFailed"));

    [RelayCommand]
    private void OpenLogFolder() => _host.OpenLogFolder();

    [RelayCommand]
    private void RunOnboarding() => _host.RunOnboarding();

    // ---- Commands ----------------------------------------------------------------------

    [RelayCommand]
    private void ResetPage(string page)
    {
        var settingsBefore = Settings.Clone();
        var styleBefore = _host.Config.DefaultStyle.Clone();
        var defaults = new GlobalSettings();
        var defaultStyle = BoxStyle.CreateDefault(ThemeKind.Dark);

        switch (page)
        {
            case nameof(SettingsPage.Appearance):
                Settings.Theme = defaults.Theme;
                Settings.ShowShortcutArrows = defaults.ShowShortcutArrows;
                Settings.ShowThumbnails = defaults.ShowThumbnails;
                Settings.Graphics = defaults.Graphics;
                Settings.LaptopMode = defaults.LaptopMode;
                CopyAppearance(defaultStyle, _host.Config.DefaultStyle);
                CopyLayout(defaultStyle, _host.Config.DefaultStyle);
                break;
            case nameof(SettingsPage.Boxes):
                Settings.OpenWithSingleClick = defaults.OpenWithSingleClick;
                Settings.TitleDoubleClick = defaults.TitleDoubleClick;
                Settings.ExpandCollapsedOnHover = defaults.ExpandCollapsedOnHover;
                Settings.DesktopDropAction = defaults.DesktopDropAction;
                Settings.HideOnDesktop = defaults.HideOnDesktop;
                Settings.ShowBoxesInFileDialogs = defaults.ShowBoxesInFileDialogs;
                Settings.ConfirmBulkThreshold = defaults.ConfirmBulkThreshold;
                Settings.SnapToGrid = defaults.SnapToGrid;
                Settings.GridSize = defaults.GridSize;
                Settings.SnapToEdges = defaults.SnapToEdges;
                Settings.SnapDistance = defaults.SnapDistance;
                Settings.DefaultSort = defaults.DefaultSort;
                Settings.SmartSuggestions = defaults.SmartSuggestions;
                break;
            case nameof(SettingsPage.Shortcuts):
                foreach (string action in ShortcutActions.All)
                {
                    ShortcutActions.Set(Settings, action, ShortcutActions.Default(action));
                }

                break;
            case nameof(SettingsPage.Startup):
                Settings.StartWithWindows = defaults.StartWithWindows;
                break;
            case nameof(SettingsPage.Backup):
                Settings.AutoSnapshotDaily = defaults.AutoSnapshotDaily;
                Settings.MaxAutoSnapshots = defaults.MaxAutoSnapshots;
                break;
            case nameof(SettingsPage.Integration):
                Settings.SuperHide = defaults.SuperHide;
                Settings.HidePublicItems = defaults.HidePublicItems;
                Settings.DesktopContextMenu = defaults.DesktopContextMenu;
                break;
            case nameof(SettingsPage.Capture):
                Settings.ScreenshotFolder = defaults.ScreenshotFolder;
                Settings.VideoFolder = defaults.VideoFolder;
                Settings.ScreenshotFormat = defaults.ScreenshotFormat;
                Settings.ScreenshotToClipboard = defaults.ScreenshotToClipboard;
                Settings.TimestampFileNames = defaults.TimestampFileNames;
                Settings.RecordingLimitSeconds = defaults.RecordingLimitSeconds;
                Settings.RecordCursor = defaults.RecordCursor;
                break;
            case nameof(SettingsPage.Experimental):
                Settings.RecordingFrameRate = defaults.RecordingFrameRate;
                Settings.HardwareVideoEncoding = defaults.HardwareVideoEncoding;
                break;
        }

        ApplyAll();
        OfferUndo(Loc.T("Settings_ResetDone"), () =>
        {
            _host.Config.Settings = settingsBefore;
            CopyAppearance(styleBefore, _host.Config.DefaultStyle);
            CopyLayout(styleBefore, _host.Config.DefaultStyle);
            ApplyAll();
        });
    }

    [RelayCommand]
    private void Undo()
    {
        var undo = _undo;
        DismissInfo();
        undo?.Invoke();
    }

    [RelayCommand]
    private void DismissInfo()
    {
        _infoTimer.Stop();
        InfoMessage = string.Empty;
        CanUndo = false;
        _undo = null;
    }

    [RelayCommand]
    private void SaveSnapshot()
    {
        string name = string.IsNullOrWhiteSpace(NewSnapshotName) ? Loc.F("Backup_DefaultSnapshotName", DateTime.Now) : NewSnapshotName.Trim();
        _host.SaveSnapshot(name);
        NewSnapshotName = string.Empty;
        RefreshSnapshots();
        ShowInfo(Loc.F("Backup_SnapshotSaved", name));
    }

    [RelayCommand]
    private void RestoreSnapshot(SnapshotItemViewModel item)
    {
        _host.RestoreSnapshot(item.Info);
        RefreshSnapshots();
    }

    [RelayCommand]
    private void DeleteSnapshot(SnapshotItemViewModel item)
    {
        _host.DeleteSnapshot(item.Info);
        RefreshSnapshots();
    }

    [RelayCommand]
    private void Export() => _host.ExportConfiguration();

    [RelayCommand]
    private void Import()
    {
        _host.ImportConfiguration();
        RefreshFromConfig();
    }

    [RelayCommand]
    private void RestoreAll() => _host.RestoreAllToDesktop();

    [RelayCommand]
    private void ShowAllHidden() => _host.ShowAllHiddenIcons();

    [RelayCommand]
    private void ApplyStyleToAll() => _host.ApplyDefaultStyleToAllBoxes();

    [RelayCommand]
    private void BringBoxesOnScreen() => _host.BringBoxesOnScreen();

    [RelayCommand]
    private void OpenStorageFolder() => _host.OpenStorageFolder();

    [RelayCommand]
    private void OpenDataFolder() => _host.OpenDataFolder();

    [RelayCommand]
    private void ResetEverything()
    {
        _host.ResetEverything();
        RefreshFromConfig();
    }

    public void RefreshSnapshots()
    {
        Snapshots.Clear();
        foreach (var snapshot in _host.ListSnapshots())
        {
            Snapshots.Add(new SnapshotItemViewModel(snapshot));
        }
    }

    /// <summary>Re-reads everything after the configuration object was replaced (import, restore, reset).</summary>
    public void RefreshFromConfig()
    {
        DefaultStyle.Load(_host.Config.DefaultStyle);
        OnPropertyChanged(string.Empty);
        RefreshShortcuts();
        RefreshSnapshots();
        SelectedPage = SettingsNavigation.Visible(SelectedPage, Settings.ShowAdvancedSettings);
    }

    public void ShowInfo(string message)
    {
        _undo = null;
        CanUndo = false;
        InfoMessage = message;
        _infoTimer.Stop();
        _infoTimer.Start();
    }

    private void OfferUndo(string message, Action undo)
    {
        InfoMessage = message;
        _undo = undo;
        CanUndo = true;
        _infoTimer.Stop();
        _infoTimer.Start();
    }

    private void ApplyAll()
    {
        _host.OnSettingsChanged(SettingsChange.Appearance);
        _host.OnSettingsChanged(SettingsChange.Graphics);
        _host.OnSettingsChanged(SettingsChange.Behavior);
        _host.OnSettingsChanged(SettingsChange.Layout);
        _host.OnSettingsChanged(SettingsChange.Sort);
        _host.OnSettingsChanged(SettingsChange.Startup);
        _host.OnSettingsChanged(SettingsChange.DesktopMenu);
        _host.OnSettingsChanged(SettingsChange.HideMode);
        _host.OnSettingsChanged(SettingsChange.Hotkey);
        _host.OnSettingsChanged(SettingsChange.FileDialogs);
        RefreshFromConfig();
    }

    private void Update<T>(T value, T current, Action<T> apply, SettingsChange change, bool reloadStyle = false, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(value, current))
        {
            return;
        }

        apply(value);
        OnPropertyChanged(property);
        _host.OnSettingsChanged(change);
        if (reloadStyle)
        {
            DefaultStyle.Load(_host.Config.DefaultStyle);
        }
    }

    private static string FormatDuration(TimeSpan span) =>
        span.TotalHours >= 1 ? Loc.F("Duration_HoursMinutes", (int)span.TotalHours, span.Minutes) : Loc.F("Duration_Minutes", Math.Max(0, (int)span.TotalMinutes));

    private static void CopyAppearance(BoxStyle from, BoxStyle to)
    {
        to.BackgroundColor = from.BackgroundColor;
        to.BackgroundOpacity = from.BackgroundOpacity;
        to.CornerRadius = from.CornerRadius;
        to.BorderColor = from.BorderColor;
        to.BorderOpacity = from.BorderOpacity;
        to.BorderThickness = from.BorderThickness;
        to.TextColor = from.TextColor;
        to.TextShadow = from.TextShadow;
        to.ShowTitle = from.ShowTitle;
        to.TitleMode = from.TitleMode;
        to.TitleFontSize = from.TitleFontSize;
        to.TitleAlignment = from.TitleAlignment;
    }

    private static void CopyLayout(BoxStyle from, BoxStyle to)
    {
        to.IconSize = from.IconSize;
        to.IconSpacing = from.IconSpacing;
        to.LabelLines = from.LabelLines;
    }
}
