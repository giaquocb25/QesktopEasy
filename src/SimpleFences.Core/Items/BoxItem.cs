namespace SimpleFences.Core.Items;

/// <summary>A file or folder shown in a box (a direct child of the box folder).</summary>
public sealed record BoxItem(string FullPath, string FileName, bool IsDirectory, DateTime LastWriteTimeUtc, long Size)
{
    private static readonly string[] ShortcutExtensions = [".lnk", ".url", ".appref-ms", ".pif"];

    public string Extension => IsDirectory ? string.Empty : Path.GetExtension(FileName);

    public bool IsShortcut => !IsDirectory && IsShortcutFileName(FileName);

    /// <summary>Name used before the shell display name is known (shortcut extensions hidden like Explorer does).</summary>
    public string DefaultDisplayName => IsShortcut ? Path.GetFileNameWithoutExtension(FileName) : FileName;

    public static bool IsShortcutFileName(string fileName) =>
        ShortcutExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);
}
