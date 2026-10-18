using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using SimpleFences.Core.FileOps;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>Core's shortcut abstraction implemented with the real IShellLink.</summary>
public sealed class ShellShortcutWriter : IShortcutWriter
{
    public void CreateShortcut(string shortcutPath, string targetPath) => ShortcutFactory.Create(shortcutPath, targetPath);
}

/// <summary>Creates and reads .lnk files through the documented IShellLink COM object.</summary>
public static class ShortcutFactory
{
    /// <summary>
    /// Writes a shortcut to <paramref name="shortcutPath"/>. IPersistFile.Save overwrites, so callers
    /// must pass a path that does not exist (SimpleFences writes to a temp name and renames without overwrite).
    /// </summary>
    public static void Create(string shortcutPath, string targetPath, string? arguments = null, string? description = null, int showCommand = Win32Const.SW_SHOWNORMAL)
    {
        var type = Type.GetTypeFromCLSID(ShellGuids.CLSID_ShellLink, throwOnError: true)!;
        object instance = Activator.CreateInstance(type)!;
        try
        {
            var link = (IShellLinkW)instance;
            Marshal.ThrowExceptionForHR(link.SetPath(targetPath));

            string? workingDirectory = Directory.Exists(targetPath) ? targetPath : Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(workingDirectory))
            {
                link.SetWorkingDirectory(workingDirectory);
            }

            if (!string.IsNullOrEmpty(arguments))
            {
                link.SetArguments(arguments);
            }

            if (!string.IsNullOrEmpty(description))
            {
                link.SetDescription(description);
            }

            link.SetShowCmd(showCommand);
            ((IPersistFile)instance).Save(shortcutPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }

    /// <summary>Returns the target path stored in a .lnk without resolving (no disk search, no UI).</summary>
    public static string? ReadTarget(string shortcutPath)
    {
        var type = Type.GetTypeFromCLSID(ShellGuids.CLSID_ShellLink, throwOnError: true)!;
        object instance = Activator.CreateInstance(type)!;
        try
        {
            ((IPersistFile)instance).Load(shortcutPath, 0);
            var sb = new StringBuilder(1024);
            int hr = ((IShellLinkW)instance).GetPath(sb, sb.Capacity, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
            return hr == 0 && sb.Length > 0 ? sb.ToString() : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }
}
