using System.Globalization;

namespace SimpleFences.Core.Install;

/// <summary>
/// Where a per-user installation lives and what Windows Settings → Apps shows for it. Everything is in the user's
/// profile and HKCU, so installing and removing never needs administrator rights.
/// </summary>
public sealed record InstallLayout(string InstallDirectory, string StartMenuShortcut, string UninstallKeyPath)
{
    public const string ExeName = "QesktopEasy.exe";
    public const string DisplayName = "Qesktop Easy";
    public const string Publisher = "GQ";
    public const string UninstallKeyName = "QesktopEasy";
    public const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>%LOCALAPPDATA%\Programs\Qesktop Easy and a shortcut in the user's Start menu.</summary>
    public static InstallLayout ForUser(string localAppData, string startMenuPrograms) => new(
        Path.Combine(localAppData, "Programs", DisplayName),
        Path.Combine(startMenuPrograms, DisplayName + ".lnk"),
        UninstallRoot + @"\" + UninstallKeyName);

    /// <summary>Test runs: every file under the sandbox folder, the registry entry under a private key.</summary>
    public static InstallLayout ForSandbox(string sandboxRoot) => new(
        Path.Combine(sandboxRoot, "Programs", DisplayName),
        Path.Combine(sandboxRoot, "StartMenu", DisplayName + ".lnk"),
        @"Software\QesktopEasy.Sandbox\Uninstall\" + UninstallKeyName);

    public string ExePath => Path.Combine(InstallDirectory, ExeName);

    /// <summary>The values of the "Apps" entry. Uninstalling runs the installed exe; the quiet variant keeps user data.</summary>
    public IReadOnlyList<KeyValuePair<string, object>> UninstallValues(string version, long sizeKb, DateTime today) =>
    [
        new("DisplayName", DisplayName),
        new("DisplayVersion", version),
        new("Publisher", Publisher),
        new("DisplayIcon", $"\"{ExePath}\",0"),
        new("InstallLocation", InstallDirectory),
        new("UninstallString", $"\"{ExePath}\" --uninstall"),
        new("QuietUninstallString", $"\"{ExePath}\" --uninstall --quiet"),
        new("NoModify", 1),
        new("NoRepair", 1),
        new("EstimatedSize", (int)Math.Clamp(sizeKb, 0, int.MaxValue)),
        new("InstallDate", today.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
    ];

    /// <summary>The running exe is the installed copy (uninstalling then also removes the program folder).</summary>
    public bool IsInstalledCopy(string? exePath) =>
        exePath is not null && SamePath(Path.GetDirectoryName(Path.GetFullPath(exePath)), InstallDirectory);

    /// <summary>
    /// The program folder may be deleted only when it is exactly this layout's folder, named "Qesktop Easy" inside a
    /// "Programs" folder, and still holds the app. Anything else (a user folder, a drive root, a different path) is
    /// never deleted.
    /// </summary>
    public bool IsOwnProgramFolder(string directory, Func<string, bool> fileExists)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string? parent = Path.GetDirectoryName(full);
        return SamePath(full, InstallDirectory)
            && string.Equals(Path.GetFileName(full), DisplayName, StringComparison.OrdinalIgnoreCase)
            && parent is not null
            && string.Equals(Path.GetFileName(parent), "Programs", StringComparison.OrdinalIgnoreCase)
            && Path.GetPathRoot(full) is { } root && !SamePath(parent, root)
            && fileExists(Path.Combine(full, ExeName));
    }

    /// <summary>Relative paths of the files to copy from <paramref name="sourceFiles"/> (full paths under <paramref name="sourceDirectory"/>).</summary>
    public static IReadOnlyList<string> FilesToCopy(string sourceDirectory, IEnumerable<string> sourceFiles)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory));
        return sourceFiles
            .Select(f => Path.GetRelativePath(root, Path.GetFullPath(f)))
            .Where(r => !r.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(r))
            .Where(r => !r.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) // debug symbols are not needed by users
            .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool SamePath(string? a, string? b) =>
        a is not null && b is not null
        && string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);
}
