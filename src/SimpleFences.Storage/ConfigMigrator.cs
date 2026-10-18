using System.Text.Json.Nodes;
using SimpleFences.Core.Models;

namespace SimpleFences.Storage;

/// <summary>
/// Upgrades configuration JSON step by step (v1 → v2 → …) before it is deserialized.
/// Version 1 is the first released format, so the production step table is empty today;
/// adding a format change means adding one step here plus a test.
/// Additive changes (new optional properties) need no step: missing values take their defaults.
/// </summary>
public sealed class ConfigMigrator
{
    private readonly IReadOnlyDictionary<int, Action<JsonObject>> _steps;
    private readonly int _targetVersion;

    public ConfigMigrator()
        : this(new Dictionary<int, Action<JsonObject>>(), AppConfig.CurrentSchemaVersion)
    {
    }

    /// <param name="steps">Key = version the step upgrades <em>from</em>.</param>
    internal ConfigMigrator(IReadOnlyDictionary<int, Action<JsonObject>> steps, int targetVersion)
    {
        _steps = steps;
        _targetVersion = targetVersion;
    }

    public int TargetVersion => _targetVersion;

    /// <summary>Migrates in place. Returns the version found in the file.</summary>
    /// <exception cref="InvalidDataException">The JSON is not an object or a step is missing.</exception>
    public int Migrate(JsonNode node)
    {
        if (node is not JsonObject root)
        {
            throw new InvalidDataException("Configuration root is not a JSON object.");
        }

        int version = ReadVersion(root);
        int original = version;
        while (version < _targetVersion)
        {
            if (!_steps.TryGetValue(version, out var step))
            {
                throw new InvalidDataException($"No migration from schema version {version}.");
            }

            step(root);
            version++;
            root["schemaVersion"] = version;
        }

        return original;
    }

    public static int ReadVersion(JsonObject root)
    {
        // Files without a version are treated as version 1 (the first format).
        if (root.TryGetPropertyValue("schemaVersion", out var value) && value is JsonValue v && v.TryGetValue(out int version))
        {
            return version;
        }

        return 1;
    }
}
