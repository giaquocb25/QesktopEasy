using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>One entry of a native popup menu.</summary>
public sealed class MenuEntry
{
    public static MenuEntry Separator { get; } = new() { IsSeparator = true };

    public int Id { get; init; }

    public string Text { get; init; } = string.Empty;

    public bool Enabled { get; init; } = true;

    public bool Checked { get; init; }

    public bool IsDefault { get; init; }

    public bool IsSeparator { get; init; }

    public IReadOnlyList<MenuEntry>? Children { get; init; }

    public static MenuEntry Item(int id, string text, bool enabled = true, bool isChecked = false, bool isDefault = false) =>
        new() { Id = id, Text = text, Enabled = enabled, Checked = isChecked, IsDefault = isDefault };

    public static MenuEntry Submenu(string text, IReadOnlyList<MenuEntry> children, bool enabled = true) =>
        new() { Text = text, Children = children, Enabled = enabled };
}

/// <summary>
/// Win32 popup menus. Native menus look like the shell's own menus, close correctly when the user
/// clicks elsewhere even though box windows are never activated, and support keyboard navigation.
/// </summary>
public static class NativeMenu
{
    /// <summary>Ids at or above this value belong to the application; lower ids are reserved for shell verbs.</summary>
    public const int CustomIdBase = 0x8000;

    private static bool s_themeInitialized;

    /// <summary>Lets native menus follow the Windows dark/light app mode (Windows 10 1903+). Cosmetic; failures are ignored.</summary>
    public static void InitializeTheme()
    {
        if (s_themeInitialized)
        {
            return;
        }

        s_themeInitialized = true;
        if (Environment.OSVersion.Version.Build < 18362)
        {
            return;
        }

        try
        {
            NativeMethods.SetPreferredAppMode(1 /* AllowDark */);
            NativeMethods.FlushMenuThemes();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            ShellLog.Warn("Dark menu support is not available on this Windows build.", ex);
        }
    }

    /// <summary>Shows the menu at a screen point (physical pixels) and returns the chosen id, or 0.</summary>
    public static int Show(MessageWindow owner, IReadOnlyList<MenuEntry> entries, POINT screenPoint)
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();
        try
        {
            Append(menu, entries);
            return Track(owner, menu, screenPoint);
        }
        finally
        {
            NativeMethods.DestroyMenu(menu); // also destroys attached submenus
        }
    }

    internal static int Track(MessageWindow owner, IntPtr menu, POINT screenPoint)
    {
        // Documented requirement for popup menus owned by background windows: make the owner
        // foreground first and post WM_NULL afterwards, otherwise the menu may not close.
        NativeMethods.SetForegroundWindow(owner.Handle);
        int cmd = NativeMethods.TrackPopupMenuEx(
            menu, Win32Const.TPM_RETURNCMD | Win32Const.TPM_RIGHTBUTTON, screenPoint.X, screenPoint.Y, owner.Handle, IntPtr.Zero);
        NativeMethods.PostMessage(owner.Handle, Win32Const.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        return cmd;
    }

    internal static void Append(IntPtr menu, IReadOnlyList<MenuEntry> entries)
    {
        bool lastWasSeparator = NativeMethods.GetMenuItemCount(menu) == 0;
        var visible = Normalize(entries);
        foreach (var entry in visible)
        {
            if (entry.IsSeparator)
            {
                if (!lastWasSeparator)
                {
                    NativeMethods.AppendMenu(menu, Win32Const.MF_SEPARATOR, UIntPtr.Zero, null);
                    lastWasSeparator = true;
                }

                continue;
            }

            uint flags = Win32Const.MF_STRING
                | (entry.Enabled ? 0 : Win32Const.MF_GRAYED)
                | (entry.Checked ? Win32Const.MF_CHECKED : 0);

            if (entry.Children is { Count: > 0 })
            {
                IntPtr sub = NativeMethods.CreatePopupMenu();
                Append(sub, entry.Children);
                NativeMethods.AppendMenu(menu, flags | Win32Const.MF_POPUP, (UIntPtr)(ulong)sub, entry.Text);
            }
            else
            {
                NativeMethods.AppendMenu(menu, flags, (UIntPtr)(uint)entry.Id, entry.Text);
                if (entry.IsDefault)
                {
                    NativeMethods.SetMenuDefaultItem(menu, (uint)entry.Id, 0);
                }
            }

            lastWasSeparator = false;
        }
    }

    /// <summary>Drops leading, trailing and repeated separators.</summary>
    internal static List<MenuEntry> Normalize(IReadOnlyList<MenuEntry> entries)
    {
        var result = new List<MenuEntry>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry.IsSeparator && (result.Count == 0 || result[^1].IsSeparator))
            {
                continue;
            }

            result.Add(entry);
        }

        while (result.Count > 0 && result[^1].IsSeparator)
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }
}
