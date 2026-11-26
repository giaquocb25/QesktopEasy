using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using SimpleFences.App.Localization;
using SimpleFences.App.Views;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.App.Services;

/// <summary>
/// Snapshots, import/export and resets. None of these ever moves files: they change layout and styles,
/// keep boxes that still hold items, and always save an automatic snapshot first so they can be undone.
/// </summary>
public sealed class BackupService
{
    private readonly AppServices _s;
    private readonly BoxCoordinator _boxes;
    private readonly WidgetDataService _widgetData;
    private readonly Action _afterConfigReplaced;

    public BackupService(AppServices services, BoxCoordinator boxes, WidgetDataService widgetData, Action afterConfigReplaced)
    {
        _s = services;
        _boxes = boxes;
        _widgetData = widgetData;
        _afterConfigReplaced = afterConfigReplaced;
    }

    public IReadOnlyList<SnapshotInfo> List() => _s.Snapshots.List();

    public void SaveSnapshot(string name) => _s.Snapshots.Save(_s.Config, name, SnapshotKind.Manual);

    public void DeleteSnapshot(SnapshotInfo snapshot, Window? owner)
    {
        if (MessageDialog.Confirm(Loc.T("Snapshot_DeleteTitle"), Loc.F("Snapshot_DeleteMessage", snapshot.Name), Loc.T("Snapshot_DeleteConfirm"), danger: true, owner: owner))
        {
            _s.Snapshots.Delete(snapshot.Path);
        }
    }

    public void RestoreSnapshot(SnapshotInfo snapshot, Window? owner)
    {
        AppConfig incoming;
        try
        {
            incoming = _s.Snapshots.Load(snapshot.Path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Error($"Snapshot '{snapshot.Path}' could not be read.", ex);
            MessageDialog.Info(Loc.T("Snapshot_ReadErrorTitle"), Loc.T("Snapshot_ReadErrorMessage"), owner);
            return;
        }

        if (!MessageDialog.Confirm(Loc.T("Restore_Title"), Loc.F("Restore_Message", snapshot.Name, incoming.Boxes.Count), Loc.T("Restore_Confirm"), owner: owner))
        {
            return;
        }

        _s.Snapshots.Save(_s.Config, Loc.T("Snapshot_BeforeRestoreName"), SnapshotKind.BeforeRestore);
        int kept = ApplyLayout(incoming, includeSettings: false);
        Finish(owner, Loc.F("Restore_Done", snapshot.Name), kept);
    }

    public void Export(Window? owner)
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Export_Title"),
            FileName = $"QesktopEasy-{DateTime.Now:yyyyMMdd-HHmm}{ConfigExchange.PackageExtension}",
            Filter = Loc.T("Export_Filter"),
            AddExtension = true,
            DefaultExt = ConfigExchange.PackageExtension,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(owner) != true)
        {
            return;
        }

        try
        {
            string version = typeof(BackupService).Assembly.GetName().Version?.ToString(3) ?? string.Empty;
            _widgetData.Flush();
            ConfigExchange.Export(_s.Config, dialog.FileName, version, _widgetData.ExportParts());
            MessageDialog.Info(Loc.T("Export_DoneTitle"), Loc.F("Export_DoneMessage", Path.GetFileName(dialog.FileName)), owner);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Export failed.", ex);
            MessageDialog.Info(Loc.T("Export_ErrorTitle"), Loc.T("Export_ErrorMessage"), owner);
        }
    }

    public void Import(Window? owner)
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Import_Title"), Filter = Loc.T("Import_Filter"), CheckFileExists = true };
        if (dialog.ShowDialog(owner) != true)
        {
            return;
        }

        ImportResult imported;
        try
        {
            imported = ConfigExchange.Import(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Warn($"Import of '{dialog.FileName}' rejected.", ex);
            string reason = ex is InvalidDataException or JsonException ? "Import_ErrorMessage" : "Import_ReadErrorMessage";
            MessageDialog.Info(Loc.T("Import_ErrorTitle"), Loc.T(reason), owner);
            return;
        }

        if (!MessageDialog.Confirm(Loc.T("Import_ConfirmTitle"), Loc.F("Import_ConfirmMessage", imported.Config.Boxes.Count), Loc.T("Import_Confirm"), owner: owner))
        {
            return;
        }

        _s.Snapshots.Save(_s.Config, Loc.T("Snapshot_BeforeImportName"), SnapshotKind.BeforeImport);
        int kept = ApplyLayout(imported.Config, includeSettings: true);
        if (imported.Parts.Count > 0)
        {
            _widgetData.ImportParts(imported.Parts); // notes and reminders (the current files stay as .bak)
        }

        Finish(owner, Loc.T("Import_Done"), kept);
    }

    public void ResetEverything(Window? owner)
    {
        if (!MessageDialog.Confirm(Loc.T("Reset_Title"), Loc.T("Reset_Message"), Loc.T("Reset_Confirm"), danger: true, owner: owner))
        {
            return;
        }

        _s.Snapshots.Save(_s.Config, Loc.T("Snapshot_BeforeResetName"), SnapshotKind.BeforeRestore);
        var settings = _s.Config.Settings;
        var fresh = new GlobalSettings
        {
            StorageFolderName = settings.StorageFolderName,
            FirstRunCompleted = true,
            LastAutoSnapshot = settings.LastAutoSnapshot,
        };
        CopySettings(fresh, settings);
        _s.Config.DefaultStyle.CopyFrom(BoxStyle.CreateDefault(ThemeKind.Dark));
        foreach (var box in _s.Config.Boxes)
        {
            box.StyleOverride = null;
            box.Sort = null;
        }

        _boxes.ReloadAll();
        _afterConfigReplaced();
        _s.Saver.Flush();
        MessageDialog.Info(Loc.T("Reset_DoneTitle"), Loc.T("Reset_DoneMessage"), owner);
    }

    /// <summary>Daily automatic snapshot (cheap: a few KB), pruned to the configured count.</summary>
    public void AutoSnapshotIfDue()
    {
        var settings = _s.Config.Settings;
        if (!settings.AutoSnapshotDaily || _s.Config.Boxes.Count == 0)
        {
            return;
        }

        if (settings.LastAutoSnapshot is { } last && DateTimeOffset.Now - last < TimeSpan.FromHours(20))
        {
            return;
        }

        try
        {
            _s.Snapshots.Save(_s.Config, Loc.T("Snapshot_AutoName"), SnapshotKind.Automatic);
            settings.LastAutoSnapshot = DateTimeOffset.Now;
            _s.Snapshots.PruneAutomatic(settings.MaxAutoSnapshots);
            _s.Saver.Request();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Automatic snapshot failed.", ex);
        }
    }

    /// <returns>Number of current boxes kept because their folders still contain items.</returns>
    private int ApplyLayout(AppConfig incoming, bool includeSettings)
    {
        var result = LayoutReconciler.Apply(_s.Config.Boxes, incoming.Boxes, b => _s.Storage.HasContent(b));
        _s.Config.Boxes.Clear();
        _s.Config.Boxes.AddRange(result.Boxes);
        _s.Config.DefaultStyle.CopyFrom(incoming.DefaultStyle);
        if (incoming.Widgets.Count > 0)
        {
            // Widget positions; note texts are kept separately and never deleted here. Layouts saved before
            // widgets existed leave the current widgets alone.
            _s.Config.Widgets = incoming.Widgets.Select(w => w.Clone()).ToList();
        }
        if (includeSettings)
        {
            var keep = _s.Config.Settings;
            var copy = incoming.Settings.Clone();
            copy.StorageFolderName = keep.StorageFolderName; // the storage folder belongs to this machine
            copy.FirstRunCompleted = true;
            copy.LastAutoSnapshot = keep.LastAutoSnapshot;
            CopySettings(copy, keep);
        }
        else
        {
            _s.Config.Settings.Theme = incoming.Settings.Theme;
        }

        ConfigValidator.Normalize(_s.Config);
        _boxes.ReloadAll();
        _afterConfigReplaced();
        _s.Snapshots.PruneAutomatic(_s.Config.Settings.MaxAutoSnapshots);
        _s.Saver.Flush();
        return result.KeptBecauseNotEmpty.Count;
    }

    private static void Finish(Window? owner, string message, int kept)
    {
        if (kept > 0)
        {
            message += "\n\n" + Loc.F("Restore_Kept", kept);
        }

        MessageDialog.Info(Loc.T("Restore_DoneTitle"), message, owner);
    }

    /// <summary>Copies values into the existing settings object (the Settings window is bound to it).</summary>
    private static void CopySettings(GlobalSettings from, GlobalSettings to)
    {
        to.Theme = from.Theme;
        to.ShowShortcutArrows = from.ShowShortcutArrows;
        to.ShowThumbnails = from.ShowThumbnails;
        to.Graphics = from.Graphics.Clone();
        to.OpenWithSingleClick = from.OpenWithSingleClick;
        to.TitleDoubleClick = from.TitleDoubleClick;
        to.ExpandCollapsedOnHover = from.ExpandCollapsedOnHover;
        to.ToggleHotkey = from.ToggleHotkey.Clone();
        to.QuickActionsHotkey = from.QuickActionsHotkey.Clone();
        to.DesktopDropAction = from.DesktopDropAction;
        to.HideOnDesktop = from.HideOnDesktop;
        to.SuperHide = from.SuperHide;
        to.HidePublicItems = from.HidePublicItems;
        to.ConfirmBulkThreshold = from.ConfirmBulkThreshold;
        to.DesktopContextMenu = from.DesktopContextMenu;
        to.ShowBoxesInFileDialogs = from.ShowBoxesInFileDialogs;
        to.BoxesVisible = from.BoxesVisible;
        to.SnapToGrid = from.SnapToGrid;
        to.GridSize = from.GridSize;
        to.SnapToEdges = from.SnapToEdges;
        to.SnapDistance = from.SnapDistance;
        to.DefaultSort = from.DefaultSort.Clone();
        to.StartWithWindows = from.StartWithWindows;
        to.AutoSnapshotDaily = from.AutoSnapshotDaily;
        to.MaxAutoSnapshots = from.MaxAutoSnapshots;
        to.StorageFolderName = from.StorageFolderName;
        to.Language = from.Language;
        to.FirstRunCompleted = from.FirstRunCompleted;
        to.ShowAdvancedSettings = from.ShowAdvancedSettings;
        to.WeatherPlace = from.WeatherPlace;
        to.TemperatureUnit = from.TemperatureUnit;
        to.LauncherHotkey = from.LauncherHotkey.Clone();
        to.ConverterHotkey = from.ConverterHotkey.Clone();
        to.CalendarFaith = from.CalendarFaith;
        to.CalendarAnnouncements = from.CalendarAnnouncements;
        to.DefaultReminderLeadMinutes = from.DefaultReminderLeadMinutes;
        to.FocusHotkey = from.FocusHotkey.Clone();
        to.SmartSuggestions = from.SmartSuggestions;
        to.LaptopMode = from.LaptopMode;
        to.Profiles = from.Profiles.Select(p => p.Clone()).ToList();
        to.ActiveProfileId = from.ActiveProfileId;
        to.LastAutoSnapshot = from.LastAutoSnapshot;
    }
}
