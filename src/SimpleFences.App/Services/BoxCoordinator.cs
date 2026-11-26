using System.IO;
using System.Windows;
using Microsoft.Win32;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.App.Views;
using SimpleFences.Core.Automation;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Services;

public sealed class BoxEntry
{
    public BoxEntry(BoxModel model, BoxViewModel viewModel, BoxWindow window)
    {
        Model = model;
        ViewModel = viewModel;
        Window = window;
    }

    public BoxModel Model { get; }

    public BoxViewModel ViewModel { get; }

    public BoxWindow Window { get; }

    public string Folder { get; set; } = string.Empty;

    public int RefreshVersion { get; set; }

    public StyleEditorWindow? Editor { get; set; }
}

/// <summary>Owns the box windows and implements everything a box can ask for.</summary>
public sealed class BoxCoordinator : IBoxActions, IStyleEditorHost, IDisposable
{
    private const int CmdRename = NativeMenu.CustomIdBase + 1;
    private const int CmdCollapse = NativeMenu.CustomIdBase + 2;
    private const int CmdSortName = NativeMenu.CustomIdBase + 10;
    private const int CmdSortType = NativeMenu.CustomIdBase + 11;
    private const int CmdSortDate = NativeMenu.CustomIdBase + 12;
    private const int CmdSortDescending = NativeMenu.CustomIdBase + 13;
    private const int CmdSortDefault = NativeMenu.CustomIdBase + 14;
    private const int CmdSortManual = NativeMenu.CustomIdBase + 15;
    private const int CmdIconBase = NativeMenu.CustomIdBase + 20;
    private const int CmdCustomize = NativeMenu.CustomIdBase + 30;
    private const int CmdAddFiles = NativeMenu.CustomIdBase + 31;
    private const int CmdAddFolder = NativeMenu.CustomIdBase + 32;
    private const int CmdOpenFolder = NativeMenu.CustomIdBase + 33;
    private const int CmdNewBox = NativeMenu.CustomIdBase + 40;
    private const int CmdDrawBox = NativeMenu.CustomIdBase + 41;
    private const int CmdHideAll = NativeMenu.CustomIdBase + 42;
    private const int CmdSettings = NativeMenu.CustomIdBase + 43;
    private const int CmdDelete = NativeMenu.CustomIdBase + 50;
    private const int CmdItemToDesktop = NativeMenu.CustomIdBase + 60;
    private const int CmdCategoryBase = NativeMenu.CustomIdBase + 70;
    private const int CmdCategoryAuto = NativeMenu.CustomIdBase + 79;
    private const int CmdHideBox = NativeMenu.CustomIdBase + 80;
    private static readonly int[] QuickIconSizes = [32, 48, 64, 80];

    private readonly AppServices _s;
    private readonly List<BoxEntry> _entries = [];
    private readonly HashSet<string> _publicOrphansNotified = new(StringComparer.OrdinalIgnoreCase);

    public BoxCoordinator(AppServices services)
    {
        _s = services;
        _s.Icons.LinkOverlayReady += () =>
        {
            foreach (var entry in _entries)
            {
                entry.ViewModel.LinkOverlay = _s.Icons.LinkOverlay;
            }
        };
        _s.Icons.EnsureLinkOverlay();
    }

    public event Action? OpenSettingsRequested;

    public event Action? DrawRequested;

    public event Action? ToggleRequested;

    /// <summary>Raised when the shared style changed from a box (so an open Settings window can refresh).</summary>
    public event Action? DefaultStyleChanged;

    public GlobalSettings Settings => _s.Config.Settings;

    public IReadOnlyList<BoxEntry> Entries => _entries;

    public BoxStyle DefaultStyle => _s.Config.DefaultStyle;

    public string HotkeyLabel { get; set; } = string.Empty;

    public IReadOnlyCollection<IntPtr> VisibleHandles() =>
        _entries.Where(e => e.Window.IsVisible && e.Window.Handle != IntPtr.Zero).Select(e => e.Window.Handle).ToList();

    /// <summary>Rectangles of the boxes on screen (widgets avoid them and snap to them).</summary>
    public IReadOnlyList<PixelRect> VisibleRects() =>
        _entries.Where(e => e.Window.IsVisible).Select(e => e.Window.CurrentWindowRect()).ToList();

    // ---- Lifetime -------------------------------------------------------------------------

    public void LoadAll()
    {
        // Skips boxes that already have a window (one created while waiting for the desktop at logon).
        foreach (var model in _s.Config.Boxes.Where(m => _entries.All(e => e.Model != m)).ToList())
        {
            AddEntry(model);
        }

        foreach (var entry in _entries)
        {
            RefreshItems(entry);
        }

        if (Settings.BoxesVisible)
        {
            ShowAll();
        }
    }

    /// <summary>Recreates every window from the configuration (after restore/import/reset).</summary>
    public void ReloadAll()
    {
        CloseAll();
        LoadAll();
        _s.Keeper?.Settle();
    }

    public void Dispose() => CloseAll();

    private void CloseAll()
    {
        foreach (var entry in _entries)
        {
            entry.Editor?.Close();
            entry.Window.Close();
        }

        _entries.Clear();
    }

    private BoxEntry AddEntry(BoxModel model)
    {
        var vm = new BoxViewModel(model) { LinkOverlay = _s.Icons.LinkOverlay };
        var window = new BoxWindow(vm, this, Graphics);
        window.Initialize();
        var entry = new BoxEntry(model, vm, window);
        _entries.Add(entry);

        try
        {
            entry.Folder = _s.Storage.EnsureBoxFolder(model);
            _s.Storage.WriteFolderLabel(model); // the box name in Explorer and Open/Save dialogs
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Cannot create the folder of box '{model.Name}'.", ex);
            entry.Folder = _s.Storage.GetBoxFolder(model);
        }

        ApplyStyle(entry);
        Position(entry);
        return entry;
    }

    // ---- Visibility, position, style ------------------------------------------------------

    public void ShowAll()
    {
        foreach (var entry in _entries.Where(e => !e.Window.IsVisible && !e.Model.IsHidden))
        {
            entry.Window.ShowAnimated();
        }

        _s.Keeper?.Settle();
    }

    public void HideAll()
    {
        foreach (var entry in _entries)
        {
            entry.Window.Hide();
        }
    }

    public void SetVisible(bool visible)
    {
        Settings.BoxesVisible = visible;
        if (visible)
        {
            ShowAll();
        }
        else
        {
            HideAll();
        }

        _s.Saver.Request();
    }

    /// <summary>Re-fits every box to the current monitors without overwriting the saved positions.</summary>
    public void RepositionAll()
    {
        foreach (var entry in _entries.Where(e => !e.Window.IsInteracting))
        {
            Position(entry);
        }
    }

    /// <summary>Moves boxes that are (mostly) off-screen back into view and saves the new positions.</summary>
    public int BringAllOnScreen()
    {
        int moved = 0;
        var areas = ScreenInfo.WorkAreas();
        foreach (var entry in _entries)
        {
            var fixedRect = LayoutMath.EnsureVisible(entry.Model.Bounds, areas, TitlePx(entry), (int)(48 * entry.Window.Scale));
            if (fixedRect != entry.Model.Bounds)
            {
                entry.Model.Bounds = fixedRect;
                entry.Window.ApplyBounds(fixedRect);
                moved++;
            }
        }

        _s.Saver.Request();
        return moved;
    }

    public void ApplyAllStyles(bool reloadIcons = false)
    {
        foreach (var entry in _entries)
        {
            double iconSize = entry.ViewModel.IconSize;
            ApplyStyle(entry);
            entry.Window.ApplyBounds(entry.Window.ExpandedBounds);
            if (reloadIcons || Math.Abs(iconSize - entry.ViewModel.IconSize) > 0.1)
            {
                ReloadIcons(entry);
            }
        }
    }

    public void ClearSelections()
    {
        foreach (var entry in _entries)
        {
            entry.ViewModel.ClearSelection();
        }
    }

    private void ApplyStyle(BoxEntry entry) =>
        entry.ViewModel.ApplyStyle(_s.Config.ResolveStyle(entry.Model), _s.Accent, Settings.ShowShortcutArrows, Graphics, _frost);

    /// <summary>Effects in use for every box (graphics preset after reduce options and system state).</summary>
    public EffectiveGraphics Graphics { get; private set; } = GraphicsPolicy.Resolve(new GraphicsOptions(), SystemVisualState.Default);

    private FrostedBackdrop? _frost;

    /// <summary>
    /// Applies new effects. Switching between a plain and a layered window (or changing the shadow) needs new
    /// windows, so the boxes are re-created; other changes are applied in place.
    /// </summary>
    public void ApplyGraphics(EffectiveGraphics graphics, FrostedBackdrop? frost)
    {
        bool newWindows = _entries.Count > 0
            && (graphics.Layered != Graphics.Layered || graphics.Shadow != Graphics.Shadow || graphics.ShadowBlur != Graphics.ShadowBlur);
        Graphics = graphics;
        _frost = frost;
        if (newWindows)
        {
            ReloadAll();
        }
        else
        {
            ApplyAllStyles();
        }
    }

    private void Position(BoxEntry entry)
    {
        var display = LayoutMath.EnsureVisible(entry.Model.Bounds, ScreenInfo.WorkAreas(), TitlePx(entry), (int)(48 * entry.Window.Scale));
        entry.Window.ApplyBounds(display);
    }

    private static int TitlePx(BoxEntry entry) => (int)Math.Ceiling(entry.ViewModel.TitleHeight * entry.Window.Scale);

    // ---- Items ----------------------------------------------------------------------------

    public void RefreshAll()
    {
        ReconcileHiddenItems();
        foreach (var entry in _entries)
        {
            RefreshItems(entry);
        }
    }

    public void RefreshFolders(IReadOnlyCollection<string> folderNames)
    {
        ReconcileHiddenItems();
        var names = new HashSet<string>(folderNames, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _entries.Where(e => names.Contains(e.Model.FolderName)))
        {
            RefreshItems(entry);
        }
    }

    /// <summary>
    /// A hidden Desktop item whose reference has left the boxes in some other way (deleted, moved in
    /// Explorer) is shown on the Desktop again. When in doubt SimpleFences errs on the side of showing.
    /// </summary>
    public void ReconcileHiddenItems()
    {
        var orphans = _s.Config.HiddenItems
            .Where(h => !File.Exists(h.ReferencePath) && !Directory.Exists(h.ReferencePath))
            .ToList();
        int removed = 0;
        foreach (var orphan in orphans)
        {
            if (orphan.IsPublic)
            {
                // Showing a Public Desktop item needs a UAC prompt, which must never appear by surprise:
                // keep the record so "Show every hidden icon again" can do it, and tell the user once.
                if (_publicOrphansNotified.Add(orphan.OriginalPath))
                {
                    _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Hide_PublicOrphan", Path.GetFileNameWithoutExtension(orphan.OriginalPath)));
                }

                continue;
            }

            _s.Transfers.RestoreVisibility(orphan);
            _s.Config.HiddenItems.Remove(orphan);
            removed++;
            Log.Info($"Reference '{orphan.ReferencePath}' is gone; '{orphan.OriginalPath}' is shown on the Desktop again.");
        }

        if (removed > 0)
        {
            _s.Saver.Request();
        }
    }

    /// <summary>Executes a plan and keeps the hidden-item records in step with what actually happened.</summary>
    private TransferResult Execute(TransferPlan plan)
    {
        var result = _s.Transfers.Execute(plan);
        var hidden = _s.Config.HiddenItems;
        bool changed = false;
        int notHidden = 0;
        foreach (var outcome in result.Outcomes.Where(o => o.Status == TransferStatus.Done && o.FinalPath is not null))
        {
            var op = outcome.Operation;
            switch (op.Kind)
            {
                case TransferKind.HideOnDesktop when outcome.NotHidden:
                    notHidden++;
                    break;
                case TransferKind.HideOnDesktop:
                    hidden.Add(new HiddenDesktopItem
                    {
                        ReferencePath = outcome.FinalPath!,
                        OriginalPath = op.Source,
                        WasHiddenBefore = outcome.OriginalWasHidden,
                        OriginalIsShortcut = !op.SourceIsDirectory && BoxItem.IsShortcutFileName(op.Source),
                        AddedSystem = outcome.AddedSystem,
                        IsPublic = op.Elevated,
                    });
                    changed = true;
                    break;
                case TransferKind.UnhideOriginal:
                    changed |= hidden.RemoveAll(h => SamePath(h.ReferencePath, op.Source)) > 0;
                    break;
                case TransferKind.Move:
                    // A reference moved to another box keeps hiding its original.
                    foreach (var h in hidden.Where(h => SamePath(h.ReferencePath, op.Source)))
                    {
                        h.ReferencePath = outcome.FinalPath!;
                        changed = true;
                    }

                    break;
            }
        }

        if (changed)
        {
            _s.Saver.Request();
        }

        if (notHidden > 0)
        {
            _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Hide_PublicNotApproved", notHidden));
        }

        var placed = result.Outcomes.Where(o => o.Status == TransferStatus.Done && o.FinalPath is not null).Select(o => o.FinalPath!).ToList();
        if (placed.Count > 0)
        {
            ItemsPlaced?.Invoke(placed);
        }

        return result;
    }

    /// <summary>Files Qesktop Easy itself just put somewhere (e.g. back on the Desktop): never "suggested" again.</summary>
    public event Action<IReadOnlyList<string>>? ItemsPlaced;

    /// <summary>"Show every hidden icon again" (Settings): un-hides all originals and removes their stand-ins.</summary>
    public void ShowAllHidden(Window? owner)
    {
        var items = _s.Config.HiddenItems.ToList();
        if (items.Count == 0)
        {
            MessageDialog.Info(Loc.T("ShowAll_NoneTitle"), Loc.T("ShowAll_NoneMessage"), owner);
            return;
        }

        int publicCount = items.Count(h => h.IsPublic);
        string message = Loc.F("ShowAll_Message", items.Count) + (publicCount > 0 ? "\n\n" + Loc.F("ShowAll_PublicNote", publicCount) : string.Empty);
        if (!MessageDialog.Confirm(Loc.T("ShowAll_Title"), message, Loc.T("ShowAll_Confirm"), owner: owner))
        {
            return;
        }

        var result = Execute(_s.Transfers.PlanShowAllHidden(items));
        RefreshAll();
        if (result.Failed > 0)
        {
            ReportFailures(result, owner);
        }
        else
        {
            MessageDialog.Info(Loc.T("ShowAll_DoneTitle"), Loc.F("ShowAll_DoneMessage", result.Succeeded), owner);
        }
    }

    /// <summary>
    /// When "hide Public Desktop items" is turned on: Public Desktop shortcuts that were only copied into boxes
    /// earlier can be hidden now (one UAC prompt). Matching is by identical file content.
    /// </summary>
    public void OfferHidePublicCopies(Window? owner)
    {
        if (_s.Storage.PublicDesktopPath is not { } publicDesktop || !Directory.Exists(publicDesktop))
        {
            return;
        }

        var tracked = new HashSet<string>(_s.Config.HiddenItems.Select(h => Path.GetFullPath(h.OriginalPath)), StringComparer.OrdinalIgnoreCase);
        var publicShortcuts = Directory.EnumerateFiles(publicDesktop)
            .Where(p => BoxItem.IsShortcutFileName(p) && !tracked.Contains(p) && !File.GetAttributes(p).HasFlag(FileAttributes.Hidden))
            .Select(p => (Path: p, Bytes: SafeRead(p)))
            .Where(x => x.Bytes is not null)
            .ToList();

        var matches = new List<(string Original, string Copy)>();
        foreach (var entry in _entries)
        {
            foreach (var file in BoxFolderScanner.Scan(entry.Folder).Where(i => i.IsShortcut))
            {
                var bytes = SafeRead(file.FullPath);
                var original = publicShortcuts.FirstOrDefault(p => bytes is not null && p.Bytes!.AsSpan().SequenceEqual(bytes));
                if (original.Path is not null && !matches.Any(m => m.Original == original.Path))
                {
                    matches.Add((original.Path, file.FullPath));
                }
            }
        }

        if (matches.Count == 0)
        {
            return;
        }

        string names = string.Join("\n", matches.Select(m => "• " + Path.GetFileNameWithoutExtension(m.Original)));
        if (!MessageDialog.Confirm(Loc.F("HidePublic_FoundTitle", matches.Count), Loc.F("HidePublic_FoundMessage", names), Loc.T("HidePublic_Confirm"), owner: owner))
        {
            return;
        }

        bool superHide = Settings.SuperHide;
        var addSystem = matches.ToDictionary(m => m.Original, m => superHide && !File.GetAttributes(m.Original).HasFlag(FileAttributes.System), StringComparer.OrdinalIgnoreCase);
        var applied = _s.Elevated.Apply(matches.Select(m => new AttributeChange(m.Original, true, addSystem[m.Original] ? true : null)).ToList());
        int done = 0;
        foreach (var (original, copy) in matches.Where(m => applied.Contains(Path.GetFullPath(m.Original))))
        {
            _s.Config.HiddenItems.Add(new HiddenDesktopItem
            {
                ReferencePath = copy,
                OriginalPath = original,
                OriginalIsShortcut = true,
                AddedSystem = addSystem[original],
                IsPublic = true,
            });
            _s.Journal.Record(new MoveRecord(DateTimeOffset.Now, "HideOnDesktop", original, copy));
            done++;
        }

        _s.Saver.Request();
        MessageDialog.Info(Loc.T("HidePublic_DoneTitle"), done > 0 ? Loc.F("HidePublic_DoneMessage", done) : Loc.T("HidePublic_Declined"), owner);
    }

    private static byte[]? SafeRead(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Length is > 0 and < 1024 * 1024 ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    public async void RefreshItems(BoxEntry entry)
    {
        int version = ++entry.RefreshVersion;
        string folder = entry.Folder;
        IReadOnlyList<BoxItem> items;
        try
        {
            items = await Task.Run(() => BoxFolderScanner.Scan(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Listing '{folder}' failed.", ex);
            return;
        }

        if (version != entry.RefreshVersion || !_entries.Contains(entry))
        {
            return;
        }

        var sort = _s.Config.ResolveSort(entry.Model);
        var sorted = ItemSorter.Sort(items, sort, i => SystemInfo.GetTypeName(i.Extension, i.IsDirectory), manualOrder: entry.Model.ItemOrder);
        var changed = entry.ViewModel.SyncItems(sorted);
        entry.ViewModel.IsManualOrder = sort.Field == SortField.Manual;
        if (sort.Field == SortField.Manual)
        {
            // The stored order follows the folder: new items are appended, items that left are dropped.
            var names = sorted.Select(i => i.FileName).ToList();
            if (entry.Model.ItemOrder is null || !names.SequenceEqual(entry.Model.ItemOrder, StringComparer.OrdinalIgnoreCase))
            {
                entry.Model.ItemOrder = names;
                _s.Saver.Request();
            }
        }

        // A shortcut that stands in for a hidden Desktop file looks like that file: no shortcut arrow.
        var standIns = new HashSet<string>(
            _s.Config.HiddenItems.Where(h => !h.OriginalIsShortcut).Select(h => Path.GetFullPath(h.ReferencePath)),
            StringComparer.OrdinalIgnoreCase);
        foreach (var item in entry.ViewModel.Items)
        {
            item.SuppressArrow = standIns.Contains(item.FullPath);
        }

        Log.Info($"Box {entry.Model.Id} refreshed: {sorted.Count} items, {changed.Count} new/changed.");
        LoadIcons(entry, changed);
    }

    public void ReloadAllIcons()
    {
        foreach (var entry in _entries)
        {
            ReloadIcons(entry);
        }
    }

    private void ReloadIcons(BoxEntry entry)
    {
        foreach (var item in entry.ViewModel.Items)
        {
            item.LoadedIcon = default;
        }

        LoadIcons(entry, entry.ViewModel.Items);
    }

    private async void LoadIcons(BoxEntry entry, IEnumerable<BoxItemViewModel> items)
    {
        int size = Math.Max(16, (int)Math.Round(entry.ViewModel.IconSize * entry.Window.Scale));
        bool thumbnails = Settings.ShowThumbnails;
        foreach (var item in items.ToList())
        {
            if (!_entries.Contains(entry))
            {
                return;
            }

            var stamp = item.Item.LastWriteTimeUtc;
            if (item.Icon is not null && item.LoadedIcon == (size, stamp))
            {
                continue;
            }

            var (image, name) = await _s.Icons.GetAsync(item.FullPath, stamp, size, thumbnails);
            if (image is not null)
            {
                item.Icon = image;
            }

            if (!string.IsNullOrWhiteSpace(name))
            {
                item.DisplayName = name;
            }

            item.LoadedIcon = (size, stamp);
        }
    }

    // ---- Create / delete ------------------------------------------------------------------

    public BoxEntry CreateBox(PixelRect? bounds = null, PixelPoint? near = null, string? name = null, bool beginRename = true)
    {
        var monitor = near is { } p ? ScreenInfo.MonitorAt(p) : ScreenInfo.Primary();
        double scale = ScreenInfo.Scale(monitor.Dpi);
        var area = ScreenInfo.ToPixelRect(monitor.WorkArea);
        int width = ScreenInfo.ToPx(360, scale), height = ScreenInfo.ToPx(250, scale);

        PixelRect rect;
        if (bounds is { } b)
        {
            rect = b;
        }
        else if (near is { } point)
        {
            rect = LayoutMath.EnsureVisible(
                new PixelRect(point.X - ScreenInfo.ToPx(24, scale), point.Y - ScreenInfo.ToPx(16, scale), width, height),
                [area], height, width);
        }
        else
        {
            var existing = _entries.Select(e => e.Model.Bounds).ToList();
            rect = LayoutMath.CascadePosition(existing, area, width, height, ScreenInfo.ToPx(24, scale), ScreenInfo.ToPx(32, scale));
        }

        var model = BoxModel.Create(name ?? NextBoxName(), rect);
        _s.Config.Boxes.Add(model);
        var entry = AddEntry(model);
        RefreshItems(entry);
        if (!Settings.BoxesVisible)
        {
            SetVisible(true);
        }
        else
        {
            entry.Window.Show();
            _s.Keeper?.Settle();
        }

        _s.Saver.Request();
        Log.Info($"Box created: {model.Id} '{model.Name}' at {rect}");
        if (beginRename)
        {
            entry.Window.BeginRename();
        }

        return entry;
    }

    /// <summary>Creates a box over a drawn region and offers to move the desktop icons found inside it.</summary>
    public void CreateBoxFromRegion(PixelRect region)
    {
        var icons = DesktopIconReader.Read()
            .Where(i => i.FileSystemPath is not null && !_s.Storage.IsInsideStorage(i.FileSystemPath))
            .ToList();
        var inside = LayoutMath.ItemsInside(region, icons, i => ScreenInfo.ToPixelRect(i.ScreenBounds));
        var entry = CreateBox(region, beginRename: false);

        if (inside.Count == 0)
        {
            MessageDialog.Info(Loc.T("Draw_NoIconsTitle"), Loc.T("Draw_NoIconsMessage"));
        }
        else
        {
            var plan = _s.Transfers.PlanAdd(inside.Select(i => i.FileSystemPath!), entry.Folder, Settings.DesktopDropAction, Settings.HideOnDesktop, Settings.SuperHide, Settings.HidePublicItems);
            var approved = TransferPreviewDialog.Show(
                Loc.F("Draw_FoundTitle", inside.Count), Loc.T("Draw_FoundMessage"), plan, Loc.T("Draw_FoundConfirm"),
                note: PublicNote(plan));
            if (approved is not null)
            {
                ExecuteAndReport(approved, entry);
            }
        }

        entry.Window.BeginRename();
    }

    public void DeleteBox(BoxEntry entry)
    {
        var plan = _s.Transfers.PlanRestoreToDesktop([entry.Folder], _s.Config.HiddenItems);
        if (!plan.IsEmpty)
        {
            var approved = TransferPreviewDialog.Show(
                Loc.F("Delete_Title", entry.Model.Name), Loc.T("Delete_Message"), plan, Loc.T("Delete_Confirm"));
            if (approved is null)
            {
                return;
            }

            var result = Execute(approved);
            ReportFailures(result);
        }
        else if (!MessageDialog.Confirm(Loc.F("Delete_EmptyTitle", entry.Model.Name), Loc.T("Delete_EmptyMessage"), Loc.T("Delete_EmptyConfirm")))
        {
            return;
        }

        if (!_s.Storage.TryRemoveEmptyFolder(entry.Model))
        {
            // Never delete files: if anything is left (unticked, locked…), the box stays.
            MessageDialog.Info(Loc.T("Delete_NotEmptyTitle"), Loc.T("Delete_NotEmptyMessage"));
            RefreshItems(entry);
            return;
        }

        entry.Editor?.Close();
        entry.Window.Close();
        _entries.Remove(entry);
        _s.Config.Boxes.Remove(entry.Model);
        _s.Saver.Request();
        Log.Info($"Box deleted: {entry.Model.Id} '{entry.Model.Name}'");
    }

    /// <summary>"Restore All Items to Desktop": preview, confirm, move everything back.</summary>
    public void RestoreAllToDesktop(Window? owner)
    {
        var plan = _s.Transfers.PlanRestoreToDesktop(_entries.Select(e => e.Folder), _s.Config.HiddenItems);
        if (plan.IsEmpty)
        {
            MessageDialog.Info(Loc.T("RestoreAll_NothingTitle"), Loc.T("RestoreAll_NothingMessage"), owner);
            return;
        }

        var approved = TransferPreviewDialog.Show(Loc.T("RestoreAll_Title"), Loc.T("RestoreAll_Message"), plan, Loc.T("RestoreAll_Confirm"), owner);
        if (approved is null)
        {
            return;
        }

        var result = Execute(approved);
        RefreshAll();
        if (result.Failed > 0)
        {
            ReportFailures(result, owner);
        }
        else
        {
            MessageDialog.Info(Loc.T("RestoreAll_DoneTitle"), Loc.F("RestoreAll_DoneMessage", result.Succeeded), owner);
        }
    }

    private string NextBoxName()
    {
        var names = new HashSet<string>(_s.Config.Boxes.Select(b => b.Name), StringComparer.CurrentCultureIgnoreCase);
        for (int n = 1; ; n++)
        {
            string name = Loc.F("Box_DefaultName", n);
            if (!names.Contains(name))
            {
                return name;
            }
        }
    }

    // ---- IBoxActions ----------------------------------------------------------------------

    public SnapContext GetSnapContext(BoxViewModel box, double scale, bool snapping)
    {
        var options = new SnapOptions(
            Settings.SnapToGrid, ScreenInfo.ToPx(Settings.GridSize, scale),
            Settings.SnapToEdges, ScreenInfo.ToPx(Settings.SnapDistance, scale),
            ScreenInfo.ToPx(8, scale));
        var others = _entries.Where(e => e.ViewModel != box && e.Window.IsVisible).Select(e => e.Window.CurrentWindowRect()).ToList();
        int minWidth = ScreenInfo.ToPx(140, scale);
        int minHeight = (int)Math.Ceiling((box.TitleHeight + 56) * scale);
        return new SnapContext(snapping ? options : SnapOptions.None, others, ScreenInfo.WorkAreas(), minWidth, minHeight);
    }

    public void BoxMoved(BoxViewModel box, PixelRect windowRect)
    {
        if (Find(box) is not { } entry)
        {
            return;
        }

        entry.Model.Bounds = entry.Window.ExpandedBounds with { X = windowRect.X, Y = windowRect.Y };
        entry.Window.ApplyBounds(entry.Model.Bounds);
        _s.Saver.Request();
    }

    public void BoxResized(BoxViewModel box, PixelRect windowRect)
    {
        if (Find(box) is not { } entry)
        {
            return;
        }

        entry.Model.Bounds = windowRect;
        entry.Window.ApplyBounds(windowRect);
        _s.Saver.Request();
    }

    public void ToggleCollapse(BoxViewModel box)
    {
        if (Find(box) is not { } entry)
        {
            return;
        }

        entry.Model.IsCollapsed = !entry.Model.IsCollapsed;
        box.IsCollapsed = entry.Model.IsCollapsed;
        entry.Window.OnCollapsedChanged();
        _s.Saver.Request();
    }

    public void TitleDoubleClicked(BoxViewModel box)
    {
        switch (Settings.TitleDoubleClick)
        {
            case TitleDoubleClickAction.Collapse:
                ToggleCollapse(box);
                break;
            case TitleDoubleClickAction.Rename:
                Find(box)?.Window.BeginRename();
                break;
        }
    }

    public void OpenItem(BoxViewModel box, BoxItemViewModel item)
    {
        var result = ShellLauncher.Open(item.FullPath, Find(box)?.Window.Handle ?? IntPtr.Zero);
        if (!result.Success && !result.Cancelled)
        {
            Log.Warn($"Opening '{item.FullPath}' failed: {result.Message}");
        }
    }

    public void RenameBox(BoxViewModel box, string newName)
    {
        newName = newName.Trim();
        if (Find(box) is not { } entry || newName.Length == 0 || newName == entry.Model.Name)
        {
            return;
        }

        if (newName.Length > ConfigValidator.MaxNameLength)
        {
            newName = newName[..ConfigValidator.MaxNameLength];
        }

        entry.Model.Name = newName;
        box.Name = newName;
        if (_s.Storage.WriteFolderLabel(entry.Model))
        {
            SystemInfo.NotifyItemChanged(entry.Folder);
        }

        _s.Saver.Request();
    }

    public void RenameItem(BoxViewModel box, BoxItemViewModel item, string newName)
    {
        if (Find(box) is not { } entry)
        {
            return;
        }

        newName = newName.Trim();
        if (newName.Length == 0 || newName == item.DisplayName)
        {
            return;
        }

        string fileName = item.Item.FileName;
        string extension = Path.GetExtension(fileName);
        // When the shell hides the extension (shortcuts, known types), the user edits only the name part.
        bool extensionHidden = !item.IsDirectory && extension.Length > 0 && !item.DisplayName.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
        string targetName = extensionHidden ? newName + extension : newName;
        if (targetName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || targetName.EndsWith('.') || targetName.EndsWith(' '))
        {
            MessageDialog.Info(Loc.T("Rename_ErrorTitle"), Loc.T("Rename_Invalid"));
            return;
        }

        string source = item.FullPath;
        string target = Path.Combine(Path.GetDirectoryName(source)!, targetName);
        bool caseOnly = string.Equals(source, target, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && NameCollision.PathExists(target))
        {
            MessageDialog.Info(Loc.T("Rename_ErrorTitle"), Loc.F("Rename_Exists", targetName));
            return;
        }

        try
        {
            if (item.IsDirectory)
            {
                if (caseOnly)
                {
                    string temp = source + ".sf-rename";
                    Directory.Move(source, temp);
                    Directory.Move(temp, target);
                }
                else
                {
                    Directory.Move(source, target);
                }
            }
            else
            {
                File.Move(source, target, overwrite: false);
            }

            _s.Journal.Record(new MoveRecord(DateTimeOffset.Now, "Rename", source, target));

            // A renamed item keeps its place in the box's own order.
            if (entry.Model.ItemOrder is { } order)
            {
                int at = order.FindIndex(n => string.Equals(n, fileName, StringComparison.OrdinalIgnoreCase));
                if (at >= 0)
                {
                    order[at] = targetName;
                    _s.Saver.Request();
                }
            }

            // A renamed stand-in still hides its Desktop original.
            foreach (var hidden in _s.Config.HiddenItems.Where(h => SamePath(h.ReferencePath, source)))
            {
                hidden.ReferencePath = target;
                _s.Saver.Request();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Rename '{source}' → '{target}' failed.", ex);
            MessageDialog.Info(Loc.T("Rename_ErrorTitle"), Loc.T("TransferError_" + FileTransferService.Classify(ex)));
        }

        RefreshItems(entry);
    }

    public DropEffects QueryDrop(BoxViewModel box, IReadOnlyList<string> paths, DropEffects allowed)
    {
        if (Find(box) is not { } entry)
        {
            return DropEffects.None;
        }

        var action = allowed.HasFlag(DropEffects.Move) ? Settings.DesktopDropAction : DesktopDropAction.Shortcut;
        TransferPlan plan;
        try
        {
            plan = _s.Transfers.PlanAdd(paths, entry.Folder, action, Settings.HideOnDesktop, Settings.SuperHide, Settings.HidePublicItems);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn("Could not evaluate dragged items.", ex);
            return DropEffects.None;
        }

        if (plan.IsEmpty)
        {
            return DropEffects.None;
        }

        // Hiding also makes the icon leave the Desktop, so it is shown as a move.
        var wanted = plan.Actionable.Any(o => o.Kind is TransferKind.Move or TransferKind.HideOnDesktop) ? DropEffects.Move
            : plan.Actionable.All(o => o.Kind == TransferKind.CopyFile) ? DropEffects.Copy
            : DropEffects.Link;
        if (allowed.HasFlag(wanted))
        {
            return wanted;
        }

        foreach (var fallback in new[] { DropEffects.Link, DropEffects.Copy, DropEffects.Move })
        {
            if (allowed.HasFlag(fallback))
            {
                return fallback;
            }
        }

        return DropEffects.None;
    }

    public void DropItems(BoxViewModel box, IReadOnlyList<string> paths, bool moveAllowed, int? insertIndex)
    {
        if (Find(box) is { } entry)
        {
            AddPaths(entry, paths, moveAllowed ? Settings.DesktopDropAction : DesktopDropAction.Shortcut, insertIndex);
        }
    }

    public bool IsOwnItems(BoxViewModel box, IReadOnlyList<string> paths) =>
        Find(box) is { } entry && paths.Count > 0
        && paths.All(p => Path.GetDirectoryName(Path.GetFullPath(p)) is { } parent && SamePath(parent, entry.Folder));

    public void ReorderItems(BoxViewModel box, IReadOnlyList<string> paths, int insertIndex)
    {
        if (Find(box) is not { } entry)
        {
            return;
        }

        var current = entry.ViewModel.Items.Select(i => i.Item.FileName).ToList();
        var order = ManualOrder.Move(current, paths.Select(Path.GetFileName).OfType<string>(), insertIndex);
        if (order.SequenceEqual(current, StringComparer.OrdinalIgnoreCase))
        {
            return; // dropped where it was: keep the current sort as is
        }

        if (_s.Config.ResolveSort(entry.Model).Field != SortField.Manual)
        {
            Log.Info($"Box {entry.Model.Id} switched to its own order (icon dragged).");
        }

        entry.Model.Sort = new SortSpec(SortField.Manual, false);
        entry.Model.ItemOrder = order;
        RefreshItems(entry);
        _s.Saver.Request();
    }

    public void DpiChanged(BoxViewModel box)
    {
        if (Find(box) is { } entry)
        {
            entry.Window.ApplyBounds(entry.Window.ExpandedBounds);
            LoadIcons(entry, entry.ViewModel.Items);
        }
    }

    // ---- Menus ----------------------------------------------------------------------------

    public void ShowItemMenu(BoxViewModel box, IReadOnlyList<BoxItemViewModel> items, POINT screenPoint, bool extendedVerbs)
    {
        if (Find(box) is not { } entry || items.Count == 0)
        {
            return;
        }

        var extras = new List<MenuEntry>
        {
            MenuEntry.Item(CmdItemToDesktop, Loc.T(items.Count == 1 ? "Item_MoveToDesktop" : "Item_MoveToDesktopMany")),
        };
        var result = ShellContextMenu.Show(_s.Messages, items.Select(i => i.FullPath).ToList(), screenPoint, extras, extendedVerbs);
        switch (result.Outcome)
        {
            case ContextMenuOutcome.RenameRequested when items.Count == 1:
                entry.Window.BeginItemRename(items[0]);
                break;
            case ContextMenuOutcome.CustomCommand when result.CustomCommandId == CmdItemToDesktop:
                MoveItemsToDesktop(entry, items);
                break;
            case ContextMenuOutcome.Failed:
                Log.Warn($"Shell context menu failed (0x{result.HResult:X8}, verb {result.Verb}).");
                break;
        }
    }

    public void ShowBoxMenu(BoxViewModel box, POINT screenPoint)
    {
        if (Find(box) is not { } entry)
        {
            return;
        }

        var sort = _s.Config.ResolveSort(entry.Model);
        int iconSize = (int)entry.ViewModel.IconSize;
        var entries = new List<MenuEntry>
        {
            MenuEntry.Item(CmdRename, Loc.T("BoxMenu_Rename")),
            MenuEntry.Item(CmdCollapse, Loc.T(entry.Model.IsCollapsed ? "BoxMenu_Expand" : "BoxMenu_Collapse")),
            MenuEntry.Separator,
            MenuEntry.Submenu(Loc.T("BoxMenu_SortBy"),
            [
                MenuEntry.Item(CmdSortName, Loc.T("Sort_Name"), isChecked: sort.Field == SortField.Name),
                MenuEntry.Item(CmdSortType, Loc.T("Sort_Type"), isChecked: sort.Field == SortField.Type),
                MenuEntry.Item(CmdSortDate, Loc.T("Sort_Date"), isChecked: sort.Field == SortField.DateModified),
                MenuEntry.Item(CmdSortManual, Loc.T("Sort_Manual"), isChecked: sort.Field == SortField.Manual),
                MenuEntry.Separator,
                MenuEntry.Item(CmdSortDescending, Loc.T("Sort_Descending"), isChecked: sort.Descending && sort.Field != SortField.Manual,
                    enabled: sort.Field != SortField.Manual),
                MenuEntry.Separator,
                MenuEntry.Item(CmdSortDefault, Loc.T("Sort_UseDefault"), isChecked: entry.Model.Sort is null),
            ]),
            MenuEntry.Submenu(Loc.T("BoxMenu_IconSize"),
                QuickIconSizes.Select((size, i) => MenuEntry.Item(CmdIconBase + i, Loc.T("IconSize_" + size), isChecked: iconSize == size)).ToList()),
            MenuEntry.Item(CmdCustomize, Loc.T("BoxMenu_Customize")),
            MenuEntry.Submenu(Loc.T("BoxMenu_Category"),
                new[] { MenuEntry.Item(CmdCategoryAuto, Loc.F("Category_Auto", CategoryName(ItemClassifier.FromBoxName(entry.Model.Name))), isChecked: entry.Model.Category is null), MenuEntry.Separator }
                    .Concat(Enum.GetValues<ItemCategory>().Select(c => MenuEntry.Item(CmdCategoryBase + (int)c, Loc.T("Category_" + c), isChecked: entry.Model.Category == c)))
                    .ToList()),
            MenuEntry.Separator,
            MenuEntry.Item(CmdAddFiles, Loc.T("BoxMenu_AddFiles")),
            MenuEntry.Item(CmdAddFolder, Loc.T("BoxMenu_AddFolder")),
            MenuEntry.Item(CmdOpenFolder, Loc.T("BoxMenu_OpenFolder")),
            MenuEntry.Separator,
            MenuEntry.Item(CmdNewBox, Loc.T("BoxMenu_NewBox")),
            MenuEntry.Item(CmdDrawBox, Loc.T("BoxMenu_DrawBox")),
            MenuEntry.Item(CmdHideAll, Loc.T("BoxMenu_HideAll") + (HotkeyLabel.Length > 0 ? "\t" + HotkeyLabel : string.Empty)),
            MenuEntry.Item(CmdSettings, Loc.T("BoxMenu_Settings")),
            MenuEntry.Separator,
            MenuEntry.Item(CmdHideBox, Loc.T("BoxMenu_HideBox")),
            MenuEntry.Item(CmdDelete, Loc.T("BoxMenu_Delete")),
        };

        int cmd = NativeMenu.Show(_s.Messages, entries, screenPoint);
        switch (cmd)
        {
            case CmdRename:
                entry.Window.BeginRename();
                break;
            case CmdCollapse:
                ToggleCollapse(box);
                break;
            case CmdSortName or CmdSortType or CmdSortDate or CmdSortDescending:
                var own = entry.Model.Sort ??= sort.Clone();
                if (cmd == CmdSortDescending)
                {
                    own.Descending = !own.Descending;
                }
                else
                {
                    own.Field = cmd == CmdSortName ? SortField.Name : cmd == CmdSortType ? SortField.Type : SortField.DateModified;
                }

                RefreshItems(entry);
                _s.Saver.Request();
                break;
            case CmdSortManual:
                // Start from what is on screen now; then icons can be dragged into place.
                entry.Model.ItemOrder = entry.ViewModel.Items.Select(i => i.Item.FileName).ToList();
                entry.Model.Sort = new SortSpec(SortField.Manual, false);
                RefreshItems(entry);
                _s.Saver.Request();
                break;
            case CmdSortDefault:
                entry.Model.Sort = null;
                RefreshItems(entry);
                _s.Saver.Request();
                break;
            case >= CmdIconBase and < CmdIconBase + 4:
                var style = entry.Model.StyleOverride ??= _s.Config.DefaultStyle.Clone();
                style.IconSize = QuickIconSizes[cmd - CmdIconBase];
                PreviewBoxStyle(entry.Model, style);
                _s.Saver.Request();
                break;
            case CmdCustomize:
                OpenStyleEditor(entry);
                break;
            case CmdAddFiles:
                AddFilesWithDialog(entry);
                break;
            case CmdAddFolder:
                AddFolderWithDialog(entry);
                break;
            case CmdOpenFolder:
                ShellLauncher.OpenFolder(entry.Folder);
                break;
            case CmdNewBox:
                CreateBox(near: new PixelPoint(screenPoint.X + 40, screenPoint.Y + 40));
                break;
            case CmdDrawBox:
                DrawRequested?.Invoke();
                break;
            case CmdHideAll:
                ToggleRequested?.Invoke();
                break;
            case CmdSettings:
                OpenSettingsRequested?.Invoke();
                break;
            case CmdDelete:
                DeleteBox(entry);
                break;
            case CmdHideBox:
                SetHidden(entry, true);
                _s.Tray?.ShowNotification(Loc.T("App_Name"), Loc.F("Box_HiddenNotice", entry.Model.Name));
                break;
            case CmdCategoryAuto:
                entry.Model.Category = null;
                _s.Saver.Request();
                break;
            case >= CmdCategoryBase and < CmdCategoryAuto when Enum.IsDefined((ItemCategory)(cmd - CmdCategoryBase)):
                entry.Model.Category = (ItemCategory)(cmd - CmdCategoryBase);
                _s.Saver.Request();
                break;
        }
    }

    private static string CategoryName(ItemCategory? category) => category is { } c ? Loc.T("Category_" + c) : Loc.T("Category_None");

    // ---- Automation (suggestions, clean-up, profiles) ------------------------------------------

    public BoxEntry? FindById(string id) => _entries.FirstOrDefault(e => e.Model.Id == id);

    /// <summary>Boxes and what they are for, for suggestions and clean-up.</summary>
    public IReadOnlyList<BoxTarget> Targets() => _entries.Select(e => new BoxTarget(e.Model.Id, e.Model.Name, e.Model.Category)).ToList();

    /// <summary>Accepted suggestion: the same as dragging the item onto the box (uses the drag setting).</summary>
    public void AddSuggested(BoxEntry entry, string path) => AddPaths(entry, [path], Settings.DesktopDropAction);

    /// <summary>
    /// Clean-up: each item stays where it is (same path, so nothing that uses it breaks); it is only hidden on the
    /// Desktop and the box gets a shortcut to it. Shown again by <see cref="ShowHiddenItems"/>.
    /// </summary>
    public TransferResult AddReferences(BoxEntry entry, IReadOnlyList<string> paths)
    {
        var plan = _s.Transfers.PlanAdd(paths, entry.Folder, DesktopDropAction.Move, true, Settings.SuperHide, false);
        var result = Execute(plan);
        RefreshItems(entry);
        return result;
    }

    /// <summary>Shows hidden Desktop items again and removes their shortcuts from the boxes (clean-up undo).</summary>
    public TransferResult ShowHiddenItems(IReadOnlyList<HiddenDesktopItem> items)
    {
        var result = Execute(_s.Transfers.PlanShowAllHidden(items));
        RefreshAll();
        ReportFailures(result);
        return result;
    }

    /// <summary>Removes a box only if its folder is empty (never deletes files).</summary>
    public bool RemoveIfEmpty(BoxEntry entry)
    {
        if (!_s.Storage.TryRemoveEmptyFolder(entry.Model))
        {
            return false;
        }

        entry.Editor?.Close();
        entry.Window.Close();
        _entries.Remove(entry);
        _s.Config.Boxes.Remove(entry.Model);
        _s.Saver.Request();
        Log.Info($"Empty box removed: {entry.Model.Id} '{entry.Model.Name}'");
        return true;
    }

    public void SetHidden(BoxEntry entry, bool hidden)
    {
        entry.Model.IsHidden = hidden;
        if (hidden)
        {
            entry.Window.Hide();
        }
        else if (Settings.BoxesVisible)
        {
            entry.Window.ShowAnimated();
            _s.Keeper?.Settle();
        }

        _s.Saver.Request();
    }

    public int HiddenBoxCount => _entries.Count(e => e.Model.IsHidden);

    public int ShowHiddenBoxes()
    {
        var hidden = _entries.Where(e => e.Model.IsHidden).ToList();
        foreach (var entry in hidden)
        {
            SetHidden(entry, false);
        }

        return hidden.Count;
    }

    // ---- Style editing (IStyleEditorHost) -------------------------------------------------

    public void OpenStyleEditor(BoxEntry entry)
    {
        if (entry.Editor is { } open)
        {
            open.Activate();
            return;
        }

        var editor = new StyleEditorWindow(this, entry.Model, entry.ViewModel);
        editor.Closed += (_, _) => entry.Editor = null;
        entry.Editor = editor;
        editor.Show();
    }

    public void PreviewBoxStyle(BoxModel box, BoxStyle? styleOverride)
    {
        if (_entries.FirstOrDefault(e => e.Model == box) is not { } entry)
        {
            return;
        }

        double iconSize = entry.ViewModel.IconSize;
        box.StyleOverride = styleOverride;
        ApplyStyle(entry);
        entry.Window.ApplyBounds(entry.Window.ExpandedBounds);
        if (Math.Abs(iconSize - entry.ViewModel.IconSize) > 0.1)
        {
            LoadIcons(entry, entry.ViewModel.Items);
        }
    }

    public void CommitBoxStyle(BoxModel box) => _s.Saver.Request();

    public void ApplyStyleToAllBoxes(BoxStyle style)
    {
        _s.Config.DefaultStyle.CopyFrom(style);
        foreach (var entry in _entries)
        {
            entry.Model.StyleOverride = null;
        }

        ApplyAllStyles();
        _s.Saver.Request();
        DefaultStyleChanged?.Invoke();
    }

    // ---- Helpers --------------------------------------------------------------------------

    private void AddFilesWithDialog(BoxEntry entry)
    {
        var dialog = new OpenFileDialog
        {
            Title = Loc.F("AddFiles_Title", entry.Model.Name),
            Multiselect = true,
            DereferenceLinks = false, // add .lnk files as themselves, not their targets
            InitialDirectory = _s.Storage.DesktopPath,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() == true)
        {
            AddPaths(entry, dialog.FileNames, Settings.DesktopDropAction);
        }
    }

    private void AddFolderWithDialog(BoxEntry entry)
    {
        var dialog = new OpenFolderDialog
        {
            Title = Loc.F("AddFolder_Title", entry.Model.Name),
            Multiselect = true,
            InitialDirectory = _s.Storage.DesktopPath,
        };
        if (dialog.ShowDialog() == true)
        {
            AddPaths(entry, dialog.FolderNames, Settings.DesktopDropAction);
        }
    }

    private void AddPaths(BoxEntry entry, IEnumerable<string> paths, DesktopDropAction action, int? insertIndex = null)
    {
        var shownBefore = entry.ViewModel.Items.Select(i => i.Item.FileName).ToList();
        TransferPlan plan;
        try
        {
            plan = _s.Transfers.PlanAdd(paths, entry.Folder, action, Settings.HideOnDesktop, Settings.SuperHide, Settings.HidePublicItems);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn("Planning an add failed.", ex);
            return;
        }

        if (plan.IsEmpty)
        {
            if (plan.Operations.Any(o => o.SkipReason == TransferSkipReason.IsStorageRoot))
            {
                MessageDialog.Info(Loc.T("Add_StorageRootTitle"), Loc.T("Add_StorageRootMessage"));
            }

            return;
        }

        string? note = PublicNote(plan);
        if (plan.ActionableCount >= Settings.ConfirmBulkThreshold)
        {
            var approved = TransferPreviewDialog.Show(Loc.F("Add_PreviewTitle", entry.Model.Name), Loc.T("Add_PreviewMessage"), plan, Loc.T("Add_PreviewConfirm"), note: note);
            if (approved is null)
            {
                return;
            }

            plan = approved;
        }

        var result = ExecuteAndReport(plan, entry);
        if (note is not null && result.Succeeded > 0)
        {
            _s.Tray?.ShowNotification(Loc.T("App_Name"), note);
        }

        // In a box with its own order, new items land where they were dropped instead of at the end.
        if (insertIndex is int index && _s.Config.ResolveSort(entry.Model).Field == SortField.Manual)
        {
            var added = result.Outcomes
                .Where(o => o.Status == TransferStatus.Done && o.FinalPath is not null
                    && Path.GetDirectoryName(o.FinalPath) is { } parent && SamePath(parent, entry.Folder))
                .Select(o => Path.GetFileName(o.FinalPath!))
                .ToList();
            if (added.Count > 0)
            {
                entry.Model.ItemOrder = ManualOrder.Move(shownBefore, added, index);
                RefreshItems(entry);
                _s.Saver.Request();
            }
        }
    }

    private void MoveItemsToDesktop(BoxEntry entry, IReadOnlyList<BoxItemViewModel> items)
    {
        var plan = _s.Transfers.PlanMoveTo(items.Select(i => i.FullPath), _s.Storage.DesktopPath, _s.Config.HiddenItems);
        if (plan.IsEmpty)
        {
            return;
        }

        if (plan.ActionableCount >= Settings.ConfirmBulkThreshold)
        {
            var approved = TransferPreviewDialog.Show(Loc.T("ToDesktop_Title"), Loc.T("ToDesktop_Message"), plan, Loc.T("ToDesktop_Confirm"));
            if (approved is null)
            {
                return;
            }

            plan = approved;
        }

        ExecuteAndReport(plan, entry);
    }

    private TransferResult ExecuteAndReport(TransferPlan plan, BoxEntry entry)
    {
        var result = Execute(plan);
        RefreshItems(entry);
        ReportFailures(result);
        return result;
    }

    private string? PublicNote(TransferPlan plan)
    {
        int count = plan.Actionable.Count(o => _s.IsPublicDesktopItem(o.Source));
        return count > 0 ? Loc.F("Add_PublicNote", count) : null;
    }

    private static void ReportFailures(TransferResult result, Window? owner = null)
    {
        if (result.Failed == 0)
        {
            return;
        }

        var lines = result.Outcomes
            .Where(o => o.Status == TransferStatus.Failed)
            .Take(12)
            .Select(o => $"• {Path.GetFileName(o.Operation.Source)} — {Loc.T("TransferError_" + o.Error)}");
        string message = string.Join("\n", lines);
        if (result.Failed > 12)
        {
            message += "\n" + Loc.F("Transfer_More", result.Failed - 12);
        }

        MessageDialog.Info(Loc.F("Transfer_FailedTitle", result.Failed), message + "\n\n" + Loc.T("Transfer_FailedHint"), owner);
    }

    private BoxEntry? Find(BoxViewModel vm) => _entries.FirstOrDefault(e => e.ViewModel == vm);
}
