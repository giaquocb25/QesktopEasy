using System.IO;
using SimpleFences.Core.Conversion;
using SimpleFences.Core.FileOps;

namespace SimpleFences.App.Services.Conversion;

/// <summary>What the user corrected in the preview of a recognizing tool (null parts = keep what was recognized).</summary>
internal sealed record RecognizedEdit(string? Text = null, IReadOnlyList<DocPage>? Pages = null, IReadOnlyList<XlsxWriter.Sheet>? Sheets = null, string? Font = null);

/// <summary>
/// A private temporary folder for a preview run: the converter writes its outputs here, the user looks at them, and
/// <see cref="Commit"/> moves them to where they would have gone (free names, nothing overwritten). Discarding deletes the
/// folder. Folders left behind by a crash are removed the next time the converter opens.
/// </summary>
public sealed class PreviewStaging : IDisposable
{
    private const string Prefix = "QesktopEasy-preview-";
    private readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public PreviewStaging()
    {
        Root = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    /// <summary>The staging folder that stands for the real output folder <paramref name="realFolder"/>.</summary>
    public string DirFor(string realFolder)
    {
        lock (_lock)
        {
            if (!_folders.TryGetValue(realFolder, out string? staged))
            {
                staged = Path.Combine(Root, _folders.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Directory.CreateDirectory(staged);
                _folders[realFolder] = staged;
            }

            return staged;
        }
    }

    /// <summary>Moves everything written into place and returns where each of <paramref name="outputs"/> ended up.</summary>
    public IReadOnlyList<string> Commit(IReadOnlyList<string> outputs)
    {
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            foreach (var (real, staged) in _folders)
            {
                Directory.CreateDirectory(real);
                foreach (string entry in Directory.EnumerateFileSystemEntries(staged))
                {
                    bool isFolder = Directory.Exists(entry);
                    string target = NameCollision.GetAvailablePath(real, Path.GetFileName(entry), isFolder);
                    if (isFolder)
                    {
                        MoveFolder(entry, target);
                    }
                    else
                    {
                        File.Move(entry, target);
                    }

                    moved[entry] = target;
                }
            }
        }

        var result = new List<string>();
        foreach (string output in outputs)
        {
            string? mapped = null;
            foreach (var (from, to) in moved)
            {
                if (output.Equals(from, StringComparison.OrdinalIgnoreCase))
                {
                    mapped = to;
                }
                else if (output.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    mapped = to + output[from.Length..];
                }
            }

            if (mapped is not null)
            {
                result.Add(mapped);
            }
        }

        return result;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.Log.Warn("Preview folder could not be removed; it is cleaned up next time.", ex);
        }
    }

    /// <summary>Removes preview folders older than a day (left by a crash or a forced exit).</summary>
    public static void CleanupOld()
    {
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(Path.GetTempPath(), Prefix + "*"))
            {
                if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-1))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Directory.Move cannot cross drives (the temp folder is usually on C:); copy then delete in that case.</summary>
    private static void MoveFolder(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return;
        }
        catch (IOException) when (!string.Equals(Path.GetPathRoot(from), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase))
        {
        }

        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
        {
            File.Move(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string dir in Directory.EnumerateDirectories(from))
        {
            MoveFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
        }

        Directory.Delete(from, recursive: true);
    }
}
