using System.Runtime.InteropServices;
using System.Text;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

public enum ContextMenuOutcome
{
    Cancelled,
    ShellVerbInvoked,
    RenameRequested,
    CustomCommand,
    Failed,
}

public sealed record ContextMenuResult(ContextMenuOutcome Outcome, int CustomCommandId = 0, string? Verb = null, int HResult = 0);

public sealed record ContextMenuItemInfo(string Text, string? Verb, bool IsSubmenu);

/// <summary>The real Windows Explorer context menu (IContextMenu) for items in a box.</summary>
public static class ShellContextMenu
{
    private const uint FirstShellId = 1;
    private const uint LastShellId = NativeMenu.CustomIdBase - 1;

    /// <summary>
    /// Shows the shell menu for items that share a folder, followed by <paramref name="extraEntries"/>.
    /// Shell verbs are executed here (except "rename", which the caller implements inline).
    /// </summary>
    public static ContextMenuResult Show(
        MessageWindow owner, IReadOnlyList<string> paths, POINT screenPoint, IReadOnlyList<MenuEntry> extraEntries, bool extendedVerbs)
    {
        using var items = ShellItemSet.Create(paths);
        if (items is null)
        {
            return new ContextMenuResult(ContextMenuOutcome.Failed);
        }

        var iid = ShellGuids.IID_IContextMenu;
        int hr = items.Parent.GetUIObjectOf(owner.Handle, (uint)items.ChildPidls.Length, items.ChildPidls, ref iid, IntPtr.Zero, out object menuObject);
        if (hr < 0 || menuObject is null)
        {
            return new ContextMenuResult(ContextMenuOutcome.Failed, HResult: hr);
        }

        IntPtr menu = NativeMethods.CreatePopupMenu();
        try
        {
            var contextMenu = (IContextMenu)menuObject;
            var contextMenu2 = menuObject as IContextMenu2;
            var contextMenu3 = menuObject as IContextMenu3;

            uint flags = Win32Const.CMF_NORMAL | Win32Const.CMF_CANRENAME | (extendedVerbs ? Win32Const.CMF_EXTENDEDVERBS : 0);
            hr = contextMenu.QueryContextMenu(menu, 0, FirstShellId, LastShellId, flags);
            if (hr < 0)
            {
                return new ContextMenuResult(ContextMenuOutcome.Failed, HResult: hr);
            }

            if (extraEntries.Count > 0)
            {
                NativeMenu.Append(menu, [MenuEntry.Separator, .. extraEntries]);
            }

            owner.MenuHook = (msg, w, l) => ForwardMenuMessage(contextMenu2, contextMenu3, msg, w, l);
            int cmd;
            try
            {
                cmd = NativeMenu.Track(owner, menu, screenPoint);
            }
            finally
            {
                owner.MenuHook = null;
            }

            if (cmd <= 0)
            {
                return new ContextMenuResult(ContextMenuOutcome.Cancelled);
            }

            if (cmd >= NativeMenu.CustomIdBase)
            {
                return new ContextMenuResult(ContextMenuOutcome.CustomCommand, cmd);
            }

            int offset = cmd - (int)FirstShellId;
            string? verb = GetVerb(contextMenu, offset);
            if (string.Equals(verb, "rename", StringComparison.OrdinalIgnoreCase))
            {
                return new ContextMenuResult(ContextMenuOutcome.RenameRequested, Verb: verb);
            }

            hr = Invoke(contextMenu, offset, owner.Handle, screenPoint, Path.GetDirectoryName(paths[0]));
            return hr >= 0
                ? new ContextMenuResult(ContextMenuOutcome.ShellVerbInvoked, Verb: verb)
                : new ContextMenuResult(ContextMenuOutcome.Failed, Verb: verb, HResult: hr);
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
            Marshal.FinalReleaseComObject(menuObject);
        }
    }

    /// <summary>Builds the shell menu without showing it and lists its top-level entries (diagnostics/tests).</summary>
    public static IReadOnlyList<ContextMenuItemInfo> Describe(IReadOnlyList<string> paths)
    {
        var result = new List<ContextMenuItemInfo>();
        using var items = ShellItemSet.Create(paths);
        if (items is null)
        {
            return result;
        }

        var iid = ShellGuids.IID_IContextMenu;
        if (items.Parent.GetUIObjectOf(IntPtr.Zero, (uint)items.ChildPidls.Length, items.ChildPidls, ref iid, IntPtr.Zero, out object menuObject) < 0)
        {
            return result;
        }

        IntPtr menu = NativeMethods.CreatePopupMenu();
        try
        {
            var contextMenu = (IContextMenu)menuObject;
            if (contextMenu.QueryContextMenu(menu, 0, FirstShellId, LastShellId, Win32Const.CMF_NORMAL | Win32Const.CMF_CANRENAME) < 0)
            {
                return result;
            }

            int count = NativeMethods.GetMenuItemCount(menu);
            for (uint i = 0; i < count; i++)
            {
                var info = new MENUITEMINFO
                {
                    cbSize = Marshal.SizeOf<MENUITEMINFO>(),
                    fMask = Win32Const.MIIM_ID | Win32Const.MIIM_FTYPE | Win32Const.MIIM_SUBMENU,
                };
                if (!NativeMethods.GetMenuItemInfo(menu, i, true, ref info) || (info.fType & Win32Const.MFT_SEPARATOR) != 0)
                {
                    continue;
                }

                var text = new StringBuilder(256);
                NativeMethods.GetMenuString(menu, i, text, text.Capacity, Win32Const.MF_BYPOSITION);
                string? verb = info.wID >= FirstShellId && info.wID <= LastShellId ? GetVerb(contextMenu, (int)(info.wID - FirstShellId)) : null;
                result.Add(new ContextMenuItemInfo(text.ToString().Replace("&", string.Empty), verb, info.hSubMenu != IntPtr.Zero));
            }

            return result;
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
            Marshal.FinalReleaseComObject(menuObject);
        }
    }

    private static IntPtr? ForwardMenuMessage(IContextMenu2? cm2, IContextMenu3? cm3, int msg, IntPtr wParam, IntPtr lParam)
    {
        bool relevant = msg is Win32Const.WM_INITMENUPOPUP or Win32Const.WM_DRAWITEM or Win32Const.WM_MEASUREITEM or Win32Const.WM_MENUCHAR;
        if (!relevant)
        {
            return null;
        }

        try
        {
            if (cm3 is not null)
            {
                if (cm3.HandleMenuMsg2(msg, wParam, lParam, out IntPtr result) >= 0)
                {
                    return result;
                }
            }
            else if (cm2 is not null && msg != Win32Const.WM_MENUCHAR)
            {
                if (cm2.HandleMenuMsg(msg, wParam, lParam) >= 0)
                {
                    return IntPtr.Zero;
                }
            }
        }
        catch (Exception ex)
        {
            ShellLog.Warn("A shell extension failed while drawing its menu.", ex);
        }

        return null;
    }

    private static string? GetVerb(IContextMenu contextMenu, int offset)
    {
        var sb = new StringBuilder(256);
        try
        {
            int hr = contextMenu.GetCommandString((UIntPtr)(uint)offset, Win32Const.GCS_VERBW, IntPtr.Zero, sb, (uint)sb.Capacity);
            return hr >= 0 && sb.Length > 0 ? sb.ToString() : null;
        }
        catch (Exception)
        {
            // Some third-party handlers throw for commands without a canonical verb.
            return null;
        }
    }

    private static int Invoke(IContextMenu contextMenu, int offset, IntPtr owner, POINT point, string? directory)
    {
        bool ctrl = NativeMethods.GetAsyncKeyState(0x11) < 0;
        bool shift = NativeMethods.GetAsyncKeyState(0x10) < 0;
        var info = new CMINVOKECOMMANDINFOEX
        {
            cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
            fMask = Win32Const.CMIC_MASK_UNICODE | Win32Const.CMIC_MASK_PTINVOKE | Win32Const.CMIC_MASK_ASYNCOK
                | (ctrl ? Win32Const.CMIC_MASK_CONTROL_DOWN : 0) | (shift ? Win32Const.CMIC_MASK_SHIFT_DOWN : 0),
            hwnd = owner,
            lpVerb = new IntPtr(offset),
            lpVerbW = new IntPtr(offset),
            lpDirectoryW = directory,
            nShow = Win32Const.SW_SHOWNORMAL,
            ptInvoke = point,
        };

        NativeMethods.AllowSetForegroundWindow(-1);
        try
        {
            return contextMenu.InvokeCommand(ref info);
        }
        catch (Exception ex)
        {
            ShellLog.Warn("A shell context-menu command failed.", ex);
            return Marshal.GetHRForException(ex);
        }
    }
}
