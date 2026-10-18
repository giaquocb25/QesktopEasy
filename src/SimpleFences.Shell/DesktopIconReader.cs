using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>An icon on the Explorer desktop. <see cref="FileSystemPath"/> is null for virtual items (This PC, Recycle Bin).</summary>
public sealed record DesktopIcon(string DisplayName, string? FileSystemPath, RECT ScreenBounds);

/// <summary>
/// Read-only access to the Explorer desktop icons and their positions through the documented
/// IShellWindows → IShellBrowser → IFolderView chain. Never moves or modifies icons.
/// Must be called on an STA thread.
/// </summary>
public static class DesktopIconReader
{
    private const int CsidlDesktop = 0;
    private const int SwcDesktop = 8;
    private const int SwfoNeedDispatch = 1;

    public static IReadOnlyList<DesktopIcon> Read()
    {
        var result = new List<DesktopIcon>();
        var comObjects = new List<object>();
        try
        {
            var type = Type.GetTypeFromCLSID(ShellGuids.CLSID_ShellWindows, throwOnError: true)!;
            object shellWindowsObject = Activator.CreateInstance(type)!;
            comObjects.Add(shellWindowsObject);

            object location = CsidlDesktop;
            object root = null!;
            object dispatch = ((IShellWindows)shellWindowsObject).FindWindowSW(ref location, ref root, SwcDesktop, out _, SwfoNeedDispatch);
            if (dispatch is null)
            {
                return result;
            }

            comObjects.Add(dispatch);
            var service = ShellGuids.SID_STopLevelBrowser;
            var iid = ShellGuids.IID_IShellBrowser;
            if (((Interop.IServiceProvider)dispatch).QueryService(ref service, ref iid, out object browserObject) < 0 || browserObject is null)
            {
                return result;
            }

            comObjects.Add(browserObject);
            if (((IShellBrowser)browserObject).QueryActiveShellView(out object viewObject) < 0 || viewObject is null)
            {
                return result;
            }

            comObjects.Add(viewObject);
            var view = (IFolderView)viewObject;

            var spacing = default(POINT);
            if (view.GetSpacing(ref spacing) < 0 || spacing.X <= 0 || spacing.Y <= 0)
            {
                spacing = new POINT(75, 75);
            }

            // Item positions are in the list view's client coordinates.
            var origin = default(POINT);
            IntPtr listView = DesktopLayer.FindDesktopListView();
            if (listView != IntPtr.Zero)
            {
                NativeMethods.ClientToScreen(listView, ref origin);
            }

            if (view.ItemCount(Win32Const.SVGIO_ALLVIEW, out int count) < 0)
            {
                return result;
            }

            for (int i = 0; i < count; i++)
            {
                if (view.Item(i, out IntPtr pidl) < 0 || pidl == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    if (view.GetItemPosition(pidl, out POINT position) < 0)
                    {
                        continue;
                    }

                    // Items of the desktop view are relative to the namespace root, i.e. absolute PIDLs.
                    string displayName = GetName(pidl, Win32Const.SIGDN_NORMALDISPLAY) ?? string.Empty;
                    string? path = GetName(pidl, Win32Const.SIGDN_FILESYSPATH);
                    var bounds = new RECT(
                        origin.X + position.X,
                        origin.Y + position.Y,
                        origin.X + position.X + spacing.X,
                        origin.Y + position.Y + spacing.Y);
                    result.Add(new DesktopIcon(displayName, path, bounds));
                }
                finally
                {
                    NativeMethods.CoTaskMemFree(pidl);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException)
        {
            ShellLog.Warn("Reading desktop icon positions failed.", ex);
        }
        finally
        {
            for (int i = comObjects.Count - 1; i >= 0; i--)
            {
                Marshal.FinalReleaseComObject(comObjects[i]);
            }
        }

        return result;
    }

    private static string? GetName(IntPtr pidl, uint sigdn)
    {
        if (NativeMethods.SHGetNameFromIDList(pidl, sigdn, out IntPtr name) < 0 || name == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(name);
        }
        finally
        {
            NativeMethods.CoTaskMemFree(name);
        }
    }
}
