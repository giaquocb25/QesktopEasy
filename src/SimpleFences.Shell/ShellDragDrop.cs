using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace SimpleFences.Shell;

[Flags]
public enum DropEffects
{
    None = 0,
    Copy = 1,
    Move = 2,
    Link = 4,
}

/// <summary>Drag source using the shell's own data object, so drops behave exactly like dragging from Explorer.</summary>
public static class ShellDragDrop
{
    /// <summary>
    /// Starts a modal drag of items that share one folder. Must be called on the UI (STA) thread while
    /// the left mouse button is down. Returns the effect reported by the drop target.
    /// </summary>
    public static DropEffects DoDragDrop(IntPtr hwnd, IReadOnlyList<string> paths, DropEffects allowed)
    {
        using var items = ShellItemSet.Create(paths);
        if (items is null)
        {
            return DropEffects.None;
        }

        var iid = ShellGuids.IID_IDataObject;
        if (items.Parent.GetUIObjectOf(hwnd, (uint)items.ChildPidls.Length, items.ChildPidls, ref iid, IntPtr.Zero, out object dataObject) < 0
            || dataObject is null)
        {
            return DropEffects.None;
        }

        try
        {
            // SHDoDragDrop adds the standard drag image and drop descriptions automatically.
            int hr = NativeMethods.SHDoDragDrop(hwnd, (ComDataObject)dataObject, IntPtr.Zero, (int)allowed, out int effect);
            return hr >= 0 ? (DropEffects)effect : DropEffects.None;
        }
        finally
        {
            Marshal.FinalReleaseComObject(dataObject);
        }
    }
}

/// <summary>Shows the shell drag image while dragging over a box (IDropTargetHelper).</summary>
public sealed class DropTargetHelper : IDisposable
{
    private object? _instance;

    public DropTargetHelper()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(ShellGuids.CLSID_DragDropHelper, throwOnError: true)!;
            _instance = Activator.CreateInstance(type);
        }
        catch (Exception ex)
        {
            ShellLog.Warn("Drag image helper is unavailable.", ex);
        }
    }

    private IDropTargetHelper? Helper => _instance as IDropTargetHelper;

    public void DragEnter(IntPtr hwnd, object dataObject, POINT screenPoint, DropEffects effect)
    {
        if (Helper is { } helper && dataObject is ComDataObject com)
        {
            Try(() => helper.DragEnter(hwnd, com, ref screenPoint, (int)effect));
        }
    }

    public void DragOver(POINT screenPoint, DropEffects effect)
    {
        if (Helper is { } helper)
        {
            Try(() => helper.DragOver(ref screenPoint, (int)effect));
        }
    }

    public void DragLeave()
    {
        if (Helper is { } helper)
        {
            Try(() => helper.DragLeave());
        }
    }

    public void Drop(object dataObject, POINT screenPoint, DropEffects effect)
    {
        if (Helper is { } helper && dataObject is ComDataObject com)
        {
            Try(() => helper.Drop(com, ref screenPoint, (int)effect));
        }
    }

    public void Dispose()
    {
        if (_instance is not null)
        {
            Marshal.FinalReleaseComObject(_instance);
            _instance = null;
        }
    }

    private static void Try(Func<int> action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            ShellLog.Warn("Drag image helper call failed.", ex);
        }
    }
}
