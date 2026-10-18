using SimpleFences.App.ViewModels;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Views;

public sealed record SnapContext(SnapOptions Options, IReadOnlyList<PixelRect> Others, IReadOnlyList<PixelRect> WorkAreas, int MinWidth, int MinHeight);

/// <summary>What a box window asks the application to do. Implemented by BoxCoordinator.</summary>
public interface IBoxActions
{
    GlobalSettings Settings { get; }

    SnapContext GetSnapContext(BoxViewModel box, double scale, bool snapping);

    void BoxMoved(BoxViewModel box, PixelRect windowRect);

    void BoxResized(BoxViewModel box, PixelRect windowRect);

    void ToggleCollapse(BoxViewModel box);

    void TitleDoubleClicked(BoxViewModel box);

    void ShowBoxMenu(BoxViewModel box, POINT screenPoint);

    void ShowItemMenu(BoxViewModel box, IReadOnlyList<BoxItemViewModel> items, POINT screenPoint, bool extendedVerbs);

    void OpenItem(BoxViewModel box, BoxItemViewModel item);

    void RenameBox(BoxViewModel box, string newName);

    void RenameItem(BoxViewModel box, BoxItemViewModel item, string newName);

    /// <summary>Effect to show while something is dragged over the box (computed once per drag).</summary>
    DropEffects QueryDrop(BoxViewModel box, IReadOnlyList<string> paths, DropEffects allowed);

    /// <summary>
    /// Performs the drop after the OLE call has returned (the source never deletes anything).
    /// <paramref name="insertIndex"/> is where the items go in a box that uses its own order.
    /// </summary>
    void DropItems(BoxViewModel box, IReadOnlyList<string> paths, bool moveAllowed, int? insertIndex);

    /// <summary>True when every dragged path is already directly in this box (dragging to arrange).</summary>
    bool IsOwnItems(BoxViewModel box, IReadOnlyList<string> paths);

    /// <summary>Moves the box's own items to the gap <paramref name="insertIndex"/>; switches the box to its own order.</summary>
    void ReorderItems(BoxViewModel box, IReadOnlyList<string> paths, int insertIndex);

    void DpiChanged(BoxViewModel box);
}
