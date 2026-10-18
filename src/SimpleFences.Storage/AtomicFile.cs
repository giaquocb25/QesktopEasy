using System.Text;

namespace SimpleFences.Storage;

/// <summary>
/// Crash-safe file replacement: write a temp file, flush it to disk, then swap it in with
/// File.Replace (which keeps the previous version as a backup). At any point there is a complete file.
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string content, string? backupPath) =>
        WriteAllBytes(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content), backupPath);

    public static void WriteAllBytes(string path, byte[] bytes, string? backupPath)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string temp = path + ".tmp";

        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        if (!File.Exists(path))
        {
            File.Move(temp, path);
            return;
        }

        try
        {
            File.Replace(temp, path, backupPath, ignoreMetadataErrors: true);
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            // File systems without ReplaceFile support (some network/FAT volumes): keep the same guarantees manually.
            if (backupPath is not null)
            {
                File.Copy(path, backupPath, overwrite: true);
            }

            File.Move(temp, path, overwrite: true);
        }
    }
}
