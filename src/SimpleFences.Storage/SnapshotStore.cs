using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Models;

namespace SimpleFences.Storage;

public sealed record SnapshotInfo(string Path, string Name, SnapshotKind Kind, DateTimeOffset CreatedAt, int BoxCount);

/// <summary>Named copies of the layout in %LOCALAPPDATA%\SimpleFences\snapshots. Snapshots never contain or move files.</summary>
public sealed class SnapshotStore
{
    private readonly AppPaths _paths;
    private readonly ConfigMigrator _migrator;

    public SnapshotStore(AppPaths paths, ConfigMigrator? migrator = null)
    {
        _paths = paths;
        _migrator = migrator ?? new ConfigMigrator();
    }

    public SnapshotInfo Save(AppConfig config, string name, SnapshotKind kind)
    {
        Directory.CreateDirectory(_paths.SnapshotsDirectory);
        var now = DateTimeOffset.Now;
        var file = new SnapshotFile { Name = name.Trim(), Kind = kind, CreatedAt = now, Config = config.Clone() };
        string baseName = $"{now:yyyyMMdd-HHmmss}-{kind.ToString().ToLowerInvariant()}-{Slug(name)}";
        string path = Path.Combine(_paths.SnapshotsDirectory, baseName + ".json");
        for (int n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(_paths.SnapshotsDirectory, $"{baseName}-{n}.json");
        }

        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(file, StorageJsonContext.Default.SnapshotFile), backupPath: null);
        Log.Info($"Snapshot saved: {Path.GetFileName(path)}");
        return new SnapshotInfo(path, file.Name, kind, now, config.Boxes.Count);
    }

    /// <summary>Newest first. Unreadable files are skipped (and logged), never deleted.</summary>
    public IReadOnlyList<SnapshotInfo> List()
    {
        if (!Directory.Exists(_paths.SnapshotsDirectory))
        {
            return [];
        }

        var list = new List<SnapshotInfo>();
        foreach (string path in Directory.EnumerateFiles(_paths.SnapshotsDirectory, "*.json"))
        {
            try
            {
                var file = ReadFile(path);
                list.Add(new SnapshotInfo(path, file.Name, file.Kind, file.CreatedAt, file.Config.Boxes.Count));
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Snapshot '{path}' is unreadable and was skipped.", ex);
            }
        }

        return list.OrderByDescending(s => s.CreatedAt).ToList();
    }

    public AppConfig Load(string path)
    {
        EnsureInsideStore(path);
        return ReadFile(path).Config;
    }

    public void Delete(string path)
    {
        EnsureInsideStore(path);
        File.Delete(path);
    }

    /// <summary>Keeps the newest <paramref name="keep"/> automatic snapshots. Manual ones are never pruned.</summary>
    public int PruneAutomatic(int keep)
    {
        var automatic = List().Where(s => s.Kind is SnapshotKind.Automatic or SnapshotKind.BeforeRestore or SnapshotKind.BeforeImport).ToList();
        int removed = 0;
        foreach (var old in automatic.Skip(Math.Max(0, keep)))
        {
            try
            {
                File.Delete(old.Path);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Could not prune snapshot '{old.Path}'.", ex);
            }
        }

        return removed;
    }

    internal static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
            else if (c is 'đ' or 'Đ')
            {
                sb.Append('d');
            }
            else if ((c == ' ' || c == '-' || c == '_') && sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }

            if (sb.Length >= 40)
            {
                break;
            }
        }

        string slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "snapshot" : slug;
    }

    private SnapshotFile ReadFile(string path)
    {
        var node = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException("Snapshot root is not an object.");
        if (node["config"] is JsonObject config && ConfigMigrator.ReadVersion(config) <= _migrator.TargetVersion)
        {
            _migrator.Migrate(config);
        }

        var file = node.Deserialize(StorageJsonContext.Default.SnapshotFile) ?? throw new InvalidDataException("Snapshot is empty.");
        file.Config ??= new AppConfig();
        ConfigValidator.Normalize(file.Config);
        return file;
    }

    private void EnsureInsideStore(string path)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetFullPath(_paths.SnapshotsDirectory) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Path is not a snapshot of this store.", nameof(path));
        }
    }
}
