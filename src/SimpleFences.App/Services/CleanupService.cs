using System.IO;
using System.Windows;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.App.Views;
using SimpleFences.Core.Automation;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;

namespace SimpleFences.App.Services;

/// <summary>
/// "Clean up the Desktop": groups the items on the Desktop by kind and, after the user checked the preview, puts
/// them into matching boxes. Nothing is deleted or moved: each item stays at its path and is only hidden on the
/// Desktop, with a shortcut in the box. The last clean-up can be undone, even after a restart.
/// </summary>
public sealed class CleanupService
{
    private readonly AppServices _s;
    private readonly BoxCoordinator _boxes;
    private readonly Func<IReadOnlyList<PixelRect>> _occupied;

    public CleanupService(AppServices services, BoxCoordinator boxes, Func<IReadOnlyList<PixelRect>> occupied)
    {
        _s = services;
        _boxes = boxes;
        _occupied = occupied;
    }

    public bool CanUndo => _s.Config.LastCleanup is { } record && (record.ReferencePaths.Count > 0 || record.CreatedBoxIds.Count > 0);

    /// <summary>Top level of the user's Desktop only: no other folder is looked at.</summary>
    public IReadOnlyList<DesktopEntry> ScanDesktop()
    {
        var result = new List<DesktopEntry>();
        string desktop = _s.Storage.DesktopPath;
        string storage = Path.GetFullPath(_s.Storage.RootPath);
        foreach (string path in Directory.EnumerateFileSystemEntries(desktop))
        {
            try
            {
                if (string.Equals(Path.GetFullPath(path), storage, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || ItemClassifier.IsIgnored(Path.GetFileName(path)))
                {
                    continue;
                }

                bool isDirectory = (attributes & FileAttributes.Directory) != 0;
                result.Add(new DesktopEntry(path, Path.GetFileName(path), isDirectory, isDirectory ? null : SuggestionService.ShortcutTarget(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Skipped '{path}' while scanning the Desktop.", ex);
            }
        }

        return result;
    }

    public void Run(Window? owner)
    {
        IReadOnlyList<DesktopEntry> entries;
        try
        {
            entries = ScanDesktop();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Desktop scan failed.", ex);
            MessageDialog.Info(Loc.T("Cleanup_Title"), Loc.T("Cleanup_ScanFailed"), owner);
            return;
        }

        var groups = CleanupPlanner.Plan(entries, _boxes.Targets());
        if (groups.Count == 0)
        {
            MessageDialog.Info(Loc.T("Cleanup_Title"), Loc.T("Cleanup_NothingToDo"), owner);
            return;
        }

        var preview = new CleanupPreviewWindow(groups, id => _boxes.FindById(id)?.Model.Name ?? string.Empty);
        if (MessageDialog.ShowOwned(preview, owner) != true)
        {
            return;
        }

        var chosen = preview.ChosenGroups();
        var record = new CleanupRecord { At = DateTimeOffset.Now };
        int done = 0, boxes = 0;
        foreach (var group in chosen)
        {
            var entry = group.BoxId is { } id ? _boxes.FindById(id) : null;
            if (entry is null)
            {
                entry = CreateCategoryBox(group.Category);
                record.CreatedBoxIds.Add(entry.Model.Id);
            }

            var paths = group.Items.Select(i => i.Path).ToList();
            var result = _boxes.AddReferences(entry, paths);
            done += result.Succeeded;
            boxes++;
            var originals = new HashSet<string>(paths.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
            record.ReferencePaths.AddRange(_s.Config.HiddenItems.Where(h => originals.Contains(Path.GetFullPath(h.OriginalPath))).Select(h => h.ReferencePath));
        }

        _s.Config.LastCleanup = record;
        _s.Saver.Flush();
        Log.Info($"Desktop clean-up: {done} items into {boxes} boxes ({record.CreatedBoxIds.Count} new).");
        if (MessageDialog.Ask(Loc.T("Cleanup_DoneTitle"), Loc.F("Cleanup_DoneMessage", done, boxes), Loc.T("Cleanup_Keep"), Loc.T("Cleanup_Undo"), owner) == false)
        {
            Undo(owner);
        }
    }

    public void Undo(Window? owner)
    {
        if (_s.Config.LastCleanup is not { } record)
        {
            return;
        }

        var references = new HashSet<string>(record.ReferencePaths, StringComparer.OrdinalIgnoreCase);
        var items = _s.Config.HiddenItems.Where(h => references.Contains(h.ReferencePath)).ToList();
        int shown = items.Count > 0 ? _boxes.ShowHiddenItems(items).Succeeded : 0;
        int removed = 0;
        foreach (string id in record.CreatedBoxIds)
        {
            if (_boxes.FindById(id) is { } entry && _boxes.RemoveIfEmpty(entry))
            {
                removed++;
            }
        }

        _s.Config.LastCleanup = null;
        _s.Saver.Flush();
        Log.Info($"Desktop clean-up undone: {shown} items shown again, {removed} boxes removed.");
        MessageDialog.Info(Loc.T("Cleanup_UndoneTitle"), Loc.F("Cleanup_UndoneMessage", shown), owner);
    }

    private BoxEntry CreateCategoryBox(ItemCategory category)
    {
        var monitor = ScreenInfo.Primary();
        double scale = ScreenInfo.Scale(monitor.Dpi);
        var bounds = LayoutMath.FindFreeSpot(_occupied(), ScreenInfo.ToPixelRect(monitor.WorkArea),
            ScreenInfo.ToPx(320, scale), ScreenInfo.ToPx(240, scale), ScreenInfo.ToPx(24, scale), ScreenInfo.ToPx(12, scale));
        var entry = _boxes.CreateBox(bounds: bounds, name: Loc.T("CategoryBox_" + category), beginRename: false);
        entry.Model.Category = category;
        _s.Saver.Request();
        return entry;
    }
}
