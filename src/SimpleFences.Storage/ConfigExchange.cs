using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SimpleFences.Core.Models;

namespace SimpleFences.Storage;

public sealed record ImportResult(AppConfig Config, IReadOnlyList<string> Repairs)
{
    /// <summary>Other parts of a backup package (notes, reminders…) by entry name, as JSON text.</summary>
    public IReadOnlyDictionary<string, string> Parts { get; init; } = new Dictionary<string, string>();

    /// <summary>When the backup package was made (unknown for a plain configuration file).</summary>
    public DateTimeOffset? CreatedAt { get; init; }
}

/// <summary>
/// Export/import chosen by the user. A backup is a small zip (<c>.qebackup</c>) with a manifest, the
/// configuration and later the notes and reminders; a plain configuration file (<c>.json</c>) is still
/// accepted for import and can still be exported.
/// </summary>
public static class ConfigExchange
{
    public const string PackageExtension = ".qebackup";
    public const string PackageFormat = "qesktop-easy-backup";
    public const int PackageVersion = 1;
    public const string ManifestEntry = "manifest.json";
    public const string ConfigEntry = "config.json";

    private const long MaxFileBytes = 20 * 1024 * 1024;
    private const long MaxEntryBytes = 10 * 1024 * 1024;
    private const int MaxEntries = 32;

    public static void Export(AppConfig config, string path, string appVersion = "", IReadOnlyDictionary<string, string>? parts = null)
    {
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            AtomicFile.WriteAllText(path, ConfigStore.Serialize(config), backupPath: null);
            return;
        }

        AtomicFile.WriteAllBytes(path, CreatePackage(config, appVersion, DateTimeOffset.Now, parts), backupPath: null);
    }

    /// <exception cref="InvalidDataException">Not a Qesktop Easy backup or configuration, damaged, or from a newer version.</exception>
    public static ImportResult Import(string path, ConfigMigrator? migrator = null)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("Import file not found.", path);
        }

        if (info.Length > MaxFileBytes)
        {
            throw new InvalidDataException("The file is too large to be a Qesktop Easy backup.");
        }

        byte[] bytes = File.ReadAllBytes(path);
        bool zip = bytes.Length >= 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K';
        return zip ? ReadPackage(bytes, migrator) : ParseConfig(Encoding.UTF8.GetString(bytes), migrator);
    }

    internal static byte[] CreatePackage(AppConfig config, string appVersion, DateTimeOffset createdAt, IReadOnlyDictionary<string, string>? parts)
    {
        parts ??= new Dictionary<string, string>();
        var contents = new List<string> { "config" };
        contents.AddRange(parts.Keys.Select(Path.GetFileNameWithoutExtension).OfType<string>());
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, ManifestEntry, Manifest(appVersion, createdAt, contents));
            WriteEntry(archive, ConfigEntry, ConfigStore.Serialize(config));
            foreach (var (name, json) in parts)
            {
                WriteEntry(archive, name, json);
            }
        }

        return buffer.ToArray();
    }

    private static ImportResult ReadPackage(byte[] bytes, ConfigMigrator? migrator)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxEntries)
            {
                throw new InvalidDataException("The backup has too many parts.");
            }

            using var manifestDocument = JsonDocument.Parse(ReadEntry(archive, ManifestEntry));
            var manifest = manifestDocument.RootElement;
            if (!manifest.TryGetProperty("format", out var format) || format.GetString() != PackageFormat)
            {
                throw new InvalidDataException("The file is not a Qesktop Easy backup.");
            }

            if (manifest.TryGetProperty("version", out var version) && version.TryGetInt32(out int v) && v > PackageVersion)
            {
                throw new InvalidDataException("The backup was created by a newer version of Qesktop Easy.");
            }

            DateTimeOffset? created = manifest.TryGetProperty("createdAt", out var c) && c.TryGetDateTimeOffset(out var at) ? at : null;
            var result = ParseConfig(ReadEntry(archive, ConfigEntry), migrator);
            var parts = archive.Entries
                .Where(e => e.FullName is not (ManifestEntry or ConfigEntry) && e.FullName.EndsWith(".json", StringComparison.Ordinal) && !e.FullName.Contains('/'))
                .ToDictionary(e => e.FullName, e => ReadEntry(archive, e.FullName), StringComparer.Ordinal);
            return result with { Parts = parts, CreatedAt = created };
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The backup is damaged.", ex);
        }
    }

    private static ImportResult ParseConfig(string json, ConfigMigrator? migrator)
    {
        var (config, fixes, newer) = ConfigStore.Parse(json, migrator ?? new ConfigMigrator());
        if (newer)
        {
            throw new InvalidDataException("The file was created by a newer version of Qesktop Easy.");
        }

        return new ImportResult(config, fixes);
    }

    private static string Manifest(string appVersion, DateTimeOffset createdAt, IReadOnlyList<string> contents)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", PackageFormat);
            writer.WriteNumber("version", PackageVersion);
            writer.WriteString("app", appVersion);
            writer.WriteString("createdAt", createdAt);
            writer.WriteStartArray("contents");
            foreach (string part in contents)
            {
                writer.WriteStringValue(part);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteEntry(ZipArchive archive, string name, string text)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text));
    }

    /// <summary>Reads one entry with a size cap (a damaged or hostile zip cannot exhaust memory).</summary>
    private static string ReadEntry(ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name) ?? throw new InvalidDataException($"The backup has no {name}.");
        if (entry.Length > MaxEntryBytes)
        {
            throw new InvalidDataException("A part of the backup is too large.");
        }

        using var stream = entry.Open();
        using var limited = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (limited.Length + read > MaxEntryBytes)
            {
                throw new InvalidDataException("A part of the backup is too large.");
            }

            limited.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(limited.ToArray());
    }
}
