using SimpleFences.Core.Items;
using SimpleFences.Core.Models;

namespace SimpleFences.Core.FileOps;

/// <summary>
/// Where box contents live: one real folder per box under a hidden root inside the user's Desktop
/// (same volume as the Desktop, so moves are atomic renames). See docs/adr/0002-box-folder-storage.md.
/// </summary>
public sealed class BoxStorage
{
    /// <summary>Marks a folder as box storage created by this app (a folder without it is never adopted).</summary>
    public const string MarkerFileName = ".qesktopeasy";
    public const string ReadmeFileName = "ĐỌC TÔI - Qesktop Easy.txt";

    public BoxStorage(string desktopPath, string storageFolderName, string? publicDesktopPath = null)
    {
        if (!ConfigValidator.IsSafeFolderName(storageFolderName))
        {
            throw new ArgumentException("Invalid storage folder name.", nameof(storageFolderName));
        }

        DesktopPath = PathUtil.Normalize(desktopPath);
        PublicDesktopPath = string.IsNullOrEmpty(publicDesktopPath) ? null : PathUtil.Normalize(publicDesktopPath);
        RootPath = Path.Combine(DesktopPath, storageFolderName);
    }

    public string DesktopPath { get; }

    public string? PublicDesktopPath { get; }

    public string RootPath { get; }

    /// <summary>
    /// Picks the storage folder name for a first run: the preferred name unless a folder with that name
    /// already exists on the Desktop and was not created by SimpleFences (never adopt the user's folder).
    /// </summary>
    public static string ChooseStorageFolderName(string desktopPath, string preferred = GlobalSettings.DefaultStorageFolderName)
    {
        for (int n = 1; n < 100; n++)
        {
            string name = n == 1 ? preferred : $"{preferred} ({n})";
            string path = Path.Combine(desktopPath, name);
            if (File.Exists(path))
            {
                continue;
            }

            if (!Directory.Exists(path) || File.Exists(Path.Combine(path, MarkerFileName)))
            {
                return name;
            }
        }

        return $"{preferred} {Guid.NewGuid():N}";
    }

    public string GetBoxFolder(BoxModel box) => Path.Combine(RootPath, box.FolderName);

    /// <summary>Creates the root (hidden, with marker and readme) if needed.</summary>
    public void EnsureRoot(string readmeText)
    {
        var root = Directory.CreateDirectory(RootPath);
        if (!root.Attributes.HasFlag(FileAttributes.Hidden))
        {
            root.Attributes |= FileAttributes.Hidden;
        }

        string marker = Path.Combine(RootPath, MarkerFileName);
        if (!File.Exists(marker))
        {
            File.WriteAllText(marker, "Qesktop Easy box storage. Do not delete while Qesktop Easy is in use.");
            File.SetAttributes(marker, File.GetAttributes(marker) | FileAttributes.Hidden);
        }

        string readme = Path.Combine(RootPath, ReadmeFileName);
        if (!File.Exists(readme))
        {
            File.WriteAllText(readme, readmeText);
        }
    }

    public string EnsureBoxFolder(BoxModel box)
    {
        string folder = GetBoxFolder(box);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    /// Makes Explorer and every Open/Save dialog (browser uploads included) show the box name for the box folder,
    /// via desktop.ini. The real folder name never changes. Best effort: returns false when it could not be written.
    /// </summary>
    public bool WriteFolderLabel(BoxModel box)
    {
        string folder = GetBoxFolder(box);
        if (!Directory.Exists(folder))
        {
            return false;
        }

        string label = new string(box.Name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        string ini = Path.Combine(folder, BoxFolderScanner.FolderLabelFileName);
        string content = "[.ShellClassInfo]\r\nLocalizedResourceName=" + label + "\r\n";
        try
        {
            if (label.Length == 0)
            {
                return false;
            }

            if (File.Exists(ini))
            {
                if (File.ReadAllText(ini) == content)
                {
                    return true;
                }

                File.SetAttributes(ini, FileAttributes.Normal);
            }

            File.WriteAllText(ini, content, System.Text.Encoding.Unicode); // UTF-16: names with Vietnamese letters
            File.SetAttributes(ini, FileAttributes.Hidden | FileAttributes.System);

            // Explorer reads desktop.ini only for folders marked ReadOnly or System. ReadOnly on a folder does not
            // make its files read-only.
            var dir = new DirectoryInfo(folder);
            if (!dir.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                dir.Attributes |= FileAttributes.ReadOnly;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True for a direct child folder of the storage root.</summary>
    public bool IsBoxFolder(string? path) =>
        path is not null && PathUtil.AreEqual(Path.GetDirectoryName(PathUtil.Normalize(path)), RootPath);

    public bool IsInsideStorage(string path) => PathUtil.IsSameOrInside(path, RootPath);

    public bool HasContent(BoxModel box) => BoxFolderScanner.Scan(GetBoxFolder(box), includeHidden: true).Count > 0;

    /// <summary>Folders under the root that no box refers to but that still contain items.</summary>
    public IReadOnlyList<string> FindOrphanFolders(IEnumerable<BoxModel> boxes)
    {
        if (!Directory.Exists(RootPath))
        {
            return [];
        }

        var known = new HashSet<string>(boxes.Select(b => b.FolderName), StringComparer.OrdinalIgnoreCase);
        var orphans = new List<string>();
        foreach (var dir in Directory.EnumerateDirectories(RootPath))
        {
            string name = Path.GetFileName(dir);
            if (!known.Contains(name) && BoxFolderScanner.Scan(dir, includeHidden: true).Count > 0)
            {
                orphans.Add(dir);
            }
        }

        return orphans;
    }

    /// <summary>Removes an empty box folder. Never deletes anything that still has content.</summary>
    public bool TryRemoveEmptyFolder(BoxModel box)
    {
        string folder = GetBoxFolder(box);
        if (!Directory.Exists(folder))
        {
            return true;
        }

        if (BoxFolderScanner.Scan(folder, includeHidden: true).Count > 0)
        {
            return false;
        }

        try
        {
            // Leftover temp files from an interrupted shortcut creation are ours and can go, and so can the label.
            foreach (var temp in Directory.EnumerateFiles(folder, BoxFolderScanner.TempPrefix + "*"))
            {
                File.Delete(temp);
            }

            string label = Path.Combine(folder, BoxFolderScanner.FolderLabelFileName);
            if (File.Exists(label))
            {
                File.SetAttributes(label, FileAttributes.Normal);
                File.Delete(label);
            }

            var dir = new DirectoryInfo(folder);
            if (dir.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                dir.Attributes &= ~FileAttributes.ReadOnly;
            }

            Directory.Delete(folder, recursive: false);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
