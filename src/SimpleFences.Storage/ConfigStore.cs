using System.Text.Json;
using System.Text.Json.Nodes;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Models;

namespace SimpleFences.Storage;

public enum ConfigSource
{
    Primary,
    Backup,
    LastGood,
    Defaults,
}

public sealed record ConfigLoadResult(
    AppConfig Config,
    ConfigSource Source,
    bool IsFirstRun,
    bool IsReadOnly,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> QuarantinedFiles);

/// <summary>Loads and saves config.json with fallbacks and crash-safe writes (ADR 0003).</summary>
public sealed class ConfigStore
{
    private readonly AppPaths _paths;
    private readonly ConfigMigrator _migrator;

    public ConfigStore(AppPaths paths, ConfigMigrator? migrator = null)
    {
        _paths = paths;
        _migrator = migrator ?? new ConfigMigrator();
    }

    /// <summary>
    /// True when the file on disk was written by a newer SimpleFences. Saving is then refused so the
    /// newer file is not overwritten with an older format.
    /// </summary>
    public bool IsReadOnly { get; private set; }

    public ConfigLoadResult Load()
    {
        _paths.EnsureCreated();
        var problems = new List<string>();
        var quarantined = new List<string>();
        bool anyFile = false;

        foreach (var (path, source) in new[]
        {
            (_paths.ConfigFile, ConfigSource.Primary),
            (_paths.BackupFile, ConfigSource.Backup),
            (_paths.LastGoodFile, ConfigSource.LastGood),
        })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            anyFile = true;
            try
            {
                var (config, fixes, readOnly) = Parse(File.ReadAllText(path), _migrator);
                foreach (var fix in fixes)
                {
                    problems.Add($"{Path.GetFileName(path)}: {fix}");
                }

                IsReadOnly = readOnly;
                if (!readOnly)
                {
                    TryCopy(path, _paths.LastGoodFile);
                }

                Log.Info($"Configuration loaded from {source} ({config.Boxes.Count} boxes, {fixes.Count} repairs, readOnly={readOnly}).");
                return new ConfigLoadResult(config, source, false, readOnly, problems, quarantined);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                problems.Add($"{Path.GetFileName(path)}: {ex.Message}");
                Log.Warn($"Configuration file '{path}' could not be read.", ex);
                if (source == ConfigSource.Primary && ex is not IOException and not UnauthorizedAccessException)
                {
                    // Move the broken primary aside: otherwise the next save would rotate it into the
                    // backup slot and destroy the good backup we are about to use.
                    string? moved = Quarantine(path);
                    if (moved is not null)
                    {
                        quarantined.Add(moved);
                    }
                }
            }
        }

        IsReadOnly = false;
        var defaults = CreateDefaults();
        return new ConfigLoadResult(defaults, ConfigSource.Defaults, !anyFile, false, problems, quarantined);
    }

    public void Save(AppConfig config)
    {
        if (IsReadOnly)
        {
            throw new InvalidOperationException("The configuration on disk was written by a newer version and is protected.");
        }

        AtomicFile.WriteAllText(_paths.ConfigFile, Serialize(config), _paths.BackupFile);
    }

    /// <summary>Lets the user start over even though a newer config exists (it is kept as a copy).</summary>
    public void ReleaseReadOnly()
    {
        if (IsReadOnly && File.Exists(_paths.ConfigFile))
        {
            Quarantine(_paths.ConfigFile, "newer");
        }

        IsReadOnly = false;
    }

    public static AppConfig CreateDefaults()
    {
        var config = new AppConfig();
        ConfigValidator.Normalize(config);
        return config;
    }

    public static string Serialize(AppConfig config) => JsonSerializer.Serialize(config, StorageJsonContext.Default.AppConfig);

    /// <summary>Parses, migrates and validates configuration JSON.</summary>
    public static (AppConfig Config, IReadOnlyList<string> Fixes, bool IsFromNewerVersion) Parse(string json, ConfigMigrator migrator)
    {
        var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
            ?? throw new InvalidDataException("Configuration is empty.");
        if (node is not JsonObject obj)
        {
            throw new InvalidDataException("Configuration root is not a JSON object.");
        }

        int version = ConfigMigrator.ReadVersion(obj);
        bool newer = version > migrator.TargetVersion;
        if (!newer)
        {
            migrator.Migrate(obj);
        }

        var config = obj.Deserialize(StorageJsonContext.Default.AppConfig)
            ?? throw new InvalidDataException("Configuration could not be deserialized.");
        var fixes = ConfigValidator.Normalize(config);
        return (config, fixes, newer);
    }

    private string? Quarantine(string path, string label = "corrupt")
    {
        try
        {
            string target = Path.Combine(_paths.DataDirectory, $"config.{label}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            for (int n = 2; File.Exists(target); n++)
            {
                target = Path.Combine(_paths.DataDirectory, $"config.{label}-{DateTime.Now:yyyyMMdd-HHmmss}-{n}.json");
            }

            File.Move(path, target);
            Log.Warn($"Moved unreadable configuration to '{target}'.");
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not move unreadable configuration '{path}' aside.", ex);
            return null;
        }
    }

    private static void TryCopy(string from, string to)
    {
        if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            File.Copy(from, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Could not refresh config.lastgood.json.", ex);
        }
    }
}
