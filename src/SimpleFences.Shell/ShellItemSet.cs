using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>
/// PIDLs for a set of file-system items that share one parent folder, plus that parent IShellFolder.
/// Used to obtain the real shell context menu and data object for the items.
/// </summary>
internal sealed class ShellItemSet : IDisposable
{
    private readonly List<IntPtr> _absolutePidls;
    private object? _parent;

    private ShellItemSet(List<IntPtr> absolutePidls, object parent, IntPtr[] childPidls)
    {
        _absolutePidls = absolutePidls;
        _parent = parent;
        ChildPidls = childPidls;
    }

    public IShellFolder Parent => (IShellFolder)(_parent ?? throw new ObjectDisposedException(nameof(ShellItemSet)));

    /// <summary>Child PIDLs; they point into the absolute PIDLs and must not be freed separately.</summary>
    public IntPtr[] ChildPidls { get; }

    public static ShellItemSet? Create(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return null;
        }

        string? parentDir = Path.GetDirectoryName(paths[0]);
        foreach (var p in paths)
        {
            if (!string.Equals(Path.GetDirectoryName(p), parentDir, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("All items must be in the same folder.", nameof(paths));
            }
        }

        var absolute = new List<IntPtr>(paths.Count);
        try
        {
            foreach (var path in paths)
            {
                if (NativeMethods.SHParseDisplayName(path, IntPtr.Zero, out IntPtr pidl, 0, out _) < 0 || pidl == IntPtr.Zero)
                {
                    FreeAll(absolute);
                    return null;
                }

                absolute.Add(pidl);
            }

            var iid = ShellGuids.IID_IShellFolder;
            if (NativeMethods.SHBindToParent(absolute[0], ref iid, out object parent, out _) < 0 || parent is null)
            {
                FreeAll(absolute);
                return null;
            }

            var children = absolute.Select(NativeMethods.ILFindLastID).ToArray();
            return new ShellItemSet(absolute, parent, children);
        }
        catch
        {
            FreeAll(absolute);
            throw;
        }
    }

    public void Dispose()
    {
        if (_parent is not null)
        {
            Marshal.FinalReleaseComObject(_parent);
            _parent = null;
        }

        FreeAll(_absolutePidls);
    }

    private static void FreeAll(List<IntPtr> pidls)
    {
        foreach (var pidl in pidls)
        {
            NativeMethods.CoTaskMemFree(pidl);
        }

        pidls.Clear();
    }
}
