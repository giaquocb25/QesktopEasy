using System.Text.Json.Nodes;
using SimpleFences.Core.FileOps;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.Tests.Storage;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly AppPaths _paths;

    public ConfigStoreTests()
    {
        _paths = new AppPaths(_temp.Combine("data"));
    }

    public void Dispose() => _temp.Dispose();

    private static AppConfig Sample(string name = "Ứng dụng")
    {
        var config = new AppConfig();
        var box = BoxModel.Create(name, new(120, 80, 420, 300));
        box.IsCollapsed = true;
        box.StyleOverride = BoxStyle.CreateDefault(ThemeKind.Light);
        box.Sort = new SortSpec(SortField.DateModified, true);
        config.Boxes.Add(box);
        config.Settings.Theme = ThemePreference.System;
        return config;
    }

    [Fact]
    public void NoFiles_IsFirstRunWithDefaults()
    {
        var result = new ConfigStore(_paths).Load();

        Assert.True(result.IsFirstRun);
        Assert.Equal(ConfigSource.Defaults, result.Source);
        Assert.Empty(result.Config.Boxes);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsEverything()
    {
        var store = new ConfigStore(_paths);
        var original = Sample();
        store.Save(original);

        var loaded = new ConfigStore(_paths).Load();

        Assert.Equal(ConfigSource.Primary, loaded.Source);
        var box = Assert.Single(loaded.Config.Boxes);
        var expected = original.Boxes[0];
        Assert.Equal(expected.Id, box.Id);
        Assert.Equal("Ứng dụng", box.Name);
        Assert.Equal(expected.Bounds, box.Bounds);
        Assert.True(box.IsCollapsed);
        Assert.True(box.StyleOverride!.SameAs(expected.StyleOverride!));
        Assert.Equal(SortField.DateModified, box.Sort!.Field);
        Assert.Equal(ThemePreference.System, loaded.Config.Settings.Theme);

        string json = File.ReadAllText(_paths.ConfigFile);
        Assert.Contains("\"theme\": \"System\"", json);
        Assert.DoesNotContain("\"right\"", json);
    }

    [Fact]
    public void SecondSave_KeepsPreviousVersionAsBackup()
    {
        var store = new ConfigStore(_paths);
        store.Save(Sample("first"));
        store.Save(Sample("second"));

        Assert.Contains("first", File.ReadAllText(_paths.BackupFile));
        Assert.Contains("second", File.ReadAllText(_paths.ConfigFile));
        Assert.False(File.Exists(_paths.ConfigFile + ".tmp"));
    }

    [Fact]
    public void CorruptPrimary_FallsBackToBackup_AndQuarantinesIt()
    {
        var store = new ConfigStore(_paths);
        store.Save(Sample("good"));
        store.Save(Sample("newer good"));
        File.WriteAllText(_paths.ConfigFile, "{ \"boxes\": [ truncated");

        var fresh = new ConfigStore(_paths);
        var result = fresh.Load();

        Assert.Equal(ConfigSource.Backup, result.Source);
        Assert.Equal("good", result.Config.Boxes[0].Name);
        Assert.Single(result.QuarantinedFiles);
        Assert.False(File.Exists(_paths.ConfigFile));
        Assert.NotEmpty(result.Problems);

        // Saving now must not rotate garbage over the good backup.
        fresh.Save(result.Config);
        Assert.Contains("good", File.ReadAllText(_paths.BackupFile));
    }

    [Fact]
    public void EverythingCorruptButLastGood_UsesLastGood()
    {
        new ConfigStore(_paths).Save(Sample("only"));
        new ConfigStore(_paths).Load(); // refreshes config.lastgood.json
        File.WriteAllText(_paths.ConfigFile, "garbage");
        File.WriteAllText(_paths.BackupFile, "garbage");

        var result = new ConfigStore(_paths).Load();

        Assert.Equal(ConfigSource.LastGood, result.Source);
        Assert.Equal("only", result.Config.Boxes[0].Name);
    }

    [Fact]
    public void EverythingCorrupt_StartsWithDefaults_ButIsNotFirstRun()
    {
        _paths.EnsureCreated();
        File.WriteAllText(_paths.ConfigFile, "[]");

        var result = new ConfigStore(_paths).Load();

        Assert.Equal(ConfigSource.Defaults, result.Source);
        Assert.False(result.IsFirstRun);
        Assert.NotEmpty(result.Problems);
    }

    [Fact]
    public void LeftoverTempFile_IsIgnored()
    {
        new ConfigStore(_paths).Save(Sample("real"));
        File.WriteAllText(_paths.ConfigFile + ".tmp", "half written {");

        var result = new ConfigStore(_paths).Load();

        Assert.Equal(ConfigSource.Primary, result.Source);
        Assert.Equal("real", result.Config.Boxes[0].Name);
    }

    [Fact]
    public void NewerSchema_IsReadOnly_AndNeverOverwritten()
    {
        _paths.EnsureCreated();
        string newer = "{ \"schemaVersion\": 99, \"boxes\": [], \"futureThing\": true }";
        File.WriteAllText(_paths.ConfigFile, newer);

        var store = new ConfigStore(_paths);
        var result = store.Load();

        Assert.True(result.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => store.Save(result.Config));
        Assert.Equal(newer, File.ReadAllText(_paths.ConfigFile));

        store.ReleaseReadOnly();
        store.Save(result.Config);
        Assert.Single(Directory.GetFiles(_paths.DataDirectory, "config.newer-*.json"));
    }

    [Fact]
    public void Load_RepairsInvalidContent()
    {
        _paths.EnsureCreated();
        File.WriteAllText(_paths.ConfigFile, """
            {
              "schemaVersion": 1,
              // comments and trailing commas are tolerated
              "boxes": [
                { "id": "abcd0000", "name": "x", "folderName": "..\\..\\Windows", "bounds": { "x": 0, "y": 0, "width": 5, "height": 5 } },
              ],
            }
            """);

        var result = new ConfigStore(_paths).Load();

        var box = Assert.Single(result.Config.Boxes);
        Assert.Equal("Box_abcd0000", box.FolderName);
        Assert.True(box.Bounds.Width >= ConfigValidator.MinBoxWidth);
    }
}

public sealed class ConfigMigratorTests
{
    [Fact]
    public void CurrentVersion_IsUnchanged()
    {
        var node = JsonNode.Parse("{ \"schemaVersion\": 1, \"boxes\": [] }")!;

        Assert.Equal(1, new ConfigMigrator().Migrate(node));
        Assert.Equal(1, (int)node["schemaVersion"]!);
    }

    [Fact]
    public void MissingVersion_IsTreatedAsVersionOne()
    {
        Assert.Equal(1, ConfigMigrator.ReadVersion(new JsonObject()));
    }

    [Fact]
    public void Steps_RunInOrder_AndBumpTheVersion()
    {
        var steps = new Dictionary<int, Action<JsonObject>>
        {
            [1] = root => root["renamed"] = root["old"]?.DeepClone(),
            [2] = root => root.Remove("old"),
        };
        var migrator = new ConfigMigrator(steps, targetVersion: 3);
        var node = JsonNode.Parse("{ \"schemaVersion\": 1, \"old\": 5 }")!;

        int from = migrator.Migrate(node);

        Assert.Equal(1, from);
        Assert.Equal(3, (int)node["schemaVersion"]!);
        Assert.Equal(5, (int)node["renamed"]!);
        Assert.Null(node["old"]);
    }

    [Fact]
    public void MissingStep_Throws()
    {
        var migrator = new ConfigMigrator(new Dictionary<int, Action<JsonObject>>(), targetVersion: 2);

        Assert.Throws<InvalidDataException>(() => migrator.Migrate(JsonNode.Parse("{ \"schemaVersion\": 1 }")!));
    }
}

public sealed class SnapshotStoreTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly AppPaths _paths;
    private readonly SnapshotStore _store;

    public SnapshotStoreTests()
    {
        _paths = new AppPaths(_temp.Combine("data"));
        _store = new SnapshotStore(_paths);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void SaveListLoad_RoundTrip()
    {
        var config = new AppConfig();
        config.Boxes.Add(BoxModel.Create("Công việc", new(0, 0, 300, 200)));

        var saved = _store.Save(config, "Bố cục làm việc", SnapshotKind.Manual);
        var listed = Assert.Single(_store.List());
        var loaded = _store.Load(listed.Path);

        Assert.Contains("bo-cuc-lam-viec", Path.GetFileName(saved.Path));
        Assert.Equal("Bố cục làm việc", listed.Name);
        Assert.Equal(1, listed.BoxCount);
        Assert.Equal("Công việc", loaded.Boxes[0].Name);
    }

    [Fact]
    public void Prune_KeepsManualSnapshots()
    {
        var config = new AppConfig();
        _store.Save(config, "manual", SnapshotKind.Manual);
        for (int i = 0; i < 4; i++)
        {
            _store.Save(config, "auto", SnapshotKind.Automatic);
        }

        int removed = _store.PruneAutomatic(keep: 2);

        Assert.Equal(2, removed);
        Assert.Equal(3, _store.List().Count);
        Assert.Contains(_store.List(), s => s.Kind == SnapshotKind.Manual);
    }

    [Fact]
    public void CorruptSnapshot_IsSkippedNotDeleted()
    {
        _store.Save(new AppConfig(), "ok", SnapshotKind.Manual);
        string bad = Path.Combine(_paths.SnapshotsDirectory, "broken.json");
        File.WriteAllText(bad, "{");

        Assert.Single(_store.List());
        Assert.True(File.Exists(bad));
    }

    [Fact]
    public void Delete_RefusesPathsOutsideTheStore()
    {
        string outside = _temp.File("victim.txt");

        Assert.Throws<ArgumentException>(() => _store.Delete(outside));
        Assert.True(File.Exists(outside));
    }

    [Theory]
    [InlineData("Đường dẫn", "duong-dan")]
    [InlineData("   ", "snapshot")]
    [InlineData("A/B\\C", "abc")]
    public void Slug(string name, string expected)
    {
        Assert.Equal(expected, SnapshotStore.Slug(name));
    }
}

public sealed class ConfigExchangeTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ExportImport_RoundTrip()
    {
        var config = new AppConfig();
        config.Boxes.Add(BoxModel.Create("Export", new(10, 10, 300, 200)));
        string path = _temp.Combine("export.json");

        ConfigExchange.Export(config, path);
        var imported = ConfigExchange.Import(path);

        Assert.Equal("Export", imported.Config.Boxes[0].Name);
    }

    [Fact]
    public void Import_RejectsGarbageAndNewerFiles()
    {
        string garbage = _temp.File("garbage.json", "not json");
        string newer = _temp.File("newer.json", "{ \"schemaVersion\": 42 }");

        Assert.ThrowsAny<Exception>(() => ConfigExchange.Import(garbage));
        Assert.Throws<InvalidDataException>(() => ConfigExchange.Import(newer));
    }
}

public sealed class MoveJournalTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void WritesOneJsonLinePerRecord()
    {
        string path = _temp.Combine("moves.log");
        var journal = new MoveJournal(path);

        journal.Record(new MoveRecord(DateTimeOffset.Now, "Move", "C:\\a.txt", "C:\\b\\a.txt"));
        journal.Record(new MoveRecord(DateTimeOffset.Now, "CreateShortcut", "D:\\x", "C:\\b\\x.lnk"));

        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, l => Assert.NotNull(JsonNode.Parse(l)));
        Assert.Contains("\"operation\":\"Move\"", lines[0]);
    }
}

public sealed class AtomicFileTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Replace_KeepsBackupAndLeavesNoTempFile()
    {
        string path = _temp.Combine("f.json");
        string backup = _temp.Combine("f.json.bak");

        AtomicFile.WriteAllText(path, "one", backup);
        AtomicFile.WriteAllText(path, "two", backup);

        Assert.Equal("two", File.ReadAllText(path));
        Assert.Equal("one", File.ReadAllText(backup));
        Assert.False(File.Exists(path + ".tmp"));
    }
}
