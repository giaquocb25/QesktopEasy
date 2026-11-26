namespace SimpleFences.Core.Items;

/// <summary>Lists the direct children of a box folder. Cheap; called on change notifications, not in a loop.</summary>
public static class BoxFolderScanner
{
    /// <summary>Prefix of temporary files SimpleFences writes while creating shortcuts.</summary>
    public const string TempPrefix = ".sf-tmp-";

    /// <summary>
    /// Written by Qesktop Easy so Explorer and Open/Save dialogs show the box name instead of "Box_1a2b3c4d".
    /// Never shown in a box, never moved back to the Desktop.
    /// </summary>
    public const string FolderLabelFileName = "desktop.ini";

    /// <param name="includeHidden">True when collecting items to restore, so nothing stays behind.</param>
    public static IReadOnlyList<BoxItem> Scan(string folder, bool includeHidden = false)
    {
        var directory = new DirectoryInfo(folder);
        if (!directory.Exists)
        {
            return [];
        }

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = includeHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
        };

        var items = new List<BoxItem>();
        try
        {
            foreach (var entry in directory.EnumerateFileSystemInfos("*", options))
            {
                if (entry.Name.StartsWith(TempPrefix, StringComparison.OrdinalIgnoreCase)
                    || (entry is FileInfo && entry.Name.Equals(FolderLabelFileName, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                items.Add(new BoxItem(
                    entry.FullName,
                    entry.Name,
                    entry is DirectoryInfo,
                    entry.LastWriteTimeUtc,
                    entry is FileInfo file ? file.Length : 0));
            }
        }
        catch (DirectoryNotFoundException)
        {
            // Folder removed while scanning.
        }
        catch (IOException)
        {
            // Transient (e.g. network/cloud provider). The next change notification rescans.
        }

        return items;
    }
}
