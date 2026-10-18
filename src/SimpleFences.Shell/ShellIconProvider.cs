using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

public sealed record ShellItemVisual(string? DisplayName, IconPixels? Icon);

/// <summary>
/// Loads real shell icons/thumbnails on a dedicated STA thread so the UI thread never blocks on
/// icon handlers, thumbnail providers or slow disks.
/// </summary>
public sealed class ShellIconProvider : IDisposable
{
    private const int FileAttributeRecallOnOpen = 0x00040000;
    private const int FileAttributeRecallOnDataAccess = 0x00400000;

    private readonly BlockingCollection<WorkItem> _queue = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Thread _thread;
    private int _disposed;

    public ShellIconProvider()
    {
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "SimpleFences.ShellIcons",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>Gets the icon (or thumbnail) and display name. Returns null if the item cannot be read.</summary>
    public Task<ShellItemVisual?> GetAsync(string path, int sizePx, bool allowThumbnail, CancellationToken cancellationToken = default)
    {
        var item = new WorkItem(WorkKind.Item, path, sizePx, allowThumbnail, cancellationToken);
        Enqueue(item);
        return item.Completion.Task;
    }

    /// <summary>Gets the standard shortcut-arrow overlay used by Explorer.</summary>
    public Task<ShellItemVisual?> GetLinkOverlayAsync(CancellationToken cancellationToken = default)
    {
        var item = new WorkItem(WorkKind.LinkOverlay, string.Empty, 0, false, cancellationToken);
        Enqueue(item);
        return item.Completion.Task;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _queue.CompleteAdding();
        _shutdown.Cancel();
        if (!_thread.Join(TimeSpan.FromSeconds(2)))
        {
            ShellLog.Warn("Icon thread did not stop within 2s (a shell extension may be busy); it is a background thread and ends with the process.");
        }

        _shutdown.Dispose();
    }

    internal static ShellItemVisual? LoadItem(string path, int sizePx, bool allowThumbnail)
    {
        if (allowThumbnail && IsCloudPlaceholder(path))
        {
            // Thumbnails of online-only files would trigger a download.
            allowThumbnail = false;
        }

        var iid = ShellGuids.IID_IShellItem;
        int hr = NativeMethods.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out object obj);
        if (hr < 0 || obj is null)
        {
            return LoadGeneric(path, sizePx);
        }

        try
        {
            var item = (IShellItem)obj;
            string? displayName = null;
            if (item.GetDisplayName(Win32Const.SIGDN_NORMALDISPLAY, out IntPtr namePtr) >= 0 && namePtr != IntPtr.Zero)
            {
                displayName = Marshal.PtrToStringUni(namePtr);
                NativeMethods.CoTaskMemFree(namePtr);
            }

            IconPixels? pixels = null;
            if (obj is IShellItemImageFactory factory)
            {
                uint flags = Win32Const.SIIGBF_RESIZETOFIT | (allowThumbnail ? 0 : Win32Const.SIIGBF_ICONONLY);
                if (factory.GetImage(new SIZE(sizePx, sizePx), flags, out IntPtr hbmp) >= 0 && hbmp != IntPtr.Zero)
                {
                    try
                    {
                        pixels = GdiImaging.FromHBitmap(hbmp);
                    }
                    finally
                    {
                        NativeMethods.DeleteObject(hbmp);
                    }
                }
            }

            return new ShellItemVisual(displayName, pixels ?? LoadGeneric(path, sizePx)?.Icon);
        }
        finally
        {
            Marshal.FinalReleaseComObject(obj);
        }
    }

    internal static ShellItemVisual? LoadLinkOverlay()
    {
        var info = new SHSTOCKICONINFO { cbSize = Marshal.SizeOf<SHSTOCKICONINFO>() };
        if (NativeMethods.SHGetStockIconInfo(Win32Const.SIID_LINK, Win32Const.SHGSI_ICON | Win32Const.SHGSI_LARGEICON, ref info) < 0
            || info.hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return new ShellItemVisual(null, GdiImaging.FromHIcon(info.hIcon));
        }
        finally
        {
            NativeMethods.DestroyIcon(info.hIcon);
        }
    }

    /// <summary>Generic icon for the file type, without touching the file (used when the item is gone or unreadable).</summary>
    private static ShellItemVisual? LoadGeneric(string path, int sizePx)
    {
        var info = new SHFILEINFO();
        uint attributes = Directory.Exists(path) ? Win32Const.FILE_ATTRIBUTE_DIRECTORY : Win32Const.FILE_ATTRIBUTE_NORMAL;
        IntPtr ok = NativeMethods.SHGetFileInfo(
            path, attributes, ref info, Marshal.SizeOf<SHFILEINFO>(),
            Win32Const.SHGFI_ICON | Win32Const.SHGFI_LARGEICON | Win32Const.SHGFI_USEFILEATTRIBUTES);
        if (ok == IntPtr.Zero || info.hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return new ShellItemVisual(null, GdiImaging.FromHIcon(info.hIcon));
        }
        finally
        {
            NativeMethods.DestroyIcon(info.hIcon);
        }
    }

    private static bool IsCloudPlaceholder(string path)
    {
        try
        {
            int attributes = (int)File.GetAttributes(path);
            return (attributes & ((int)FileAttributes.Offline | FileAttributeRecallOnOpen | FileAttributeRecallOnDataAccess)) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void Enqueue(WorkItem item)
    {
        try
        {
            if (!_queue.IsAddingCompleted && _queue.TryAdd(item))
            {
                return;
            }
        }
        catch (InvalidOperationException)
        {
            // Disposed concurrently.
        }

        item.Completion.TrySetResult(null);
    }

    private void Run()
    {
        try
        {
            foreach (var item in _queue.GetConsumingEnumerable(_shutdown.Token))
            {
                if (item.CancellationToken.IsCancellationRequested)
                {
                    item.Completion.TrySetCanceled(item.CancellationToken);
                    continue;
                }

                try
                {
                    var result = item.Kind == WorkKind.LinkOverlay
                        ? LoadLinkOverlay()
                        : LoadItem(item.Path, item.SizePx, item.AllowThumbnail);
                    item.Completion.TrySetResult(result);
                }
                catch (Exception ex)
                {
                    ShellLog.Warn($"Icon load failed for '{item.Path}'.", ex);
                    item.Completion.TrySetResult(null);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
        finally
        {
            while (_queue.TryTake(out var pending))
            {
                pending.Completion.TrySetResult(null);
            }
        }
    }

    private enum WorkKind
    {
        Item,
        LinkOverlay,
    }

    private sealed record WorkItem(WorkKind Kind, string Path, int SizePx, bool AllowThumbnail, CancellationToken CancellationToken)
    {
        public TaskCompletionSource<ShellItemVisual?> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
