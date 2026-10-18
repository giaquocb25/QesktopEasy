namespace SimpleFences.Core.FileOps;

/// <summary>Explorer-style "keep both" naming: "Report (2).docx", "Folder (2)". Never overwrites.</summary>
public static class NameCollision
{
    public static bool PathExists(string path) => File.Exists(path) || Directory.Exists(path);

    public static string GetAvailablePath(string directory, string fileName, bool isDirectory, Func<string, bool>? exists = null)
    {
        exists ??= PathExists;
        string candidate = Path.Combine(directory, fileName);
        if (!exists(candidate))
        {
            return candidate;
        }

        string stem = isDirectory ? fileName : Path.GetFileNameWithoutExtension(fileName);
        string extension = isDirectory ? string.Empty : Path.GetExtension(fileName);
        for (int n = 2; n < 10_000; n++)
        {
            candidate = Path.Combine(directory, $"{stem} ({n}){extension}");
            if (!exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{stem} ({Guid.NewGuid():N}){extension}");
    }
}
