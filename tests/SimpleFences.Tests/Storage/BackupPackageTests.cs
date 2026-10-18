using System.IO.Compression;
using System.Text;
using SimpleFences.Core.Models;
using SimpleFences.Storage;

namespace SimpleFences.Tests.Storage;

/// <summary>The .qebackup package: a zip with a manifest, the configuration and later notes/reminders.</summary>
public sealed class BackupPackageTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private static AppConfig SampleConfig()
    {
        var config = new AppConfig();
        config.Boxes.Add(BoxModel.Create("Công việc", new(10, 10, 300, 200)));
        config.Settings.Graphics.Preset = SimpleFences.Core.Graphics.GraphicsPreset.High;
        config.Settings.QuickActionsHotkey = new HotkeySetting { Key = "K" };
        return config;
    }

    [Fact]
    public void Export_WritesAZipWithManifestAndConfig_AndImportReadsItBack()
    {
        string path = _temp.Combine("backup" + ConfigExchange.PackageExtension);

        ConfigExchange.Export(SampleConfig(), path, "0.9.0", new Dictionary<string, string> { ["notes.json"] = "{\"notes\":[]}" });

        using (var zip = ZipFile.OpenRead(path))
        {
            Assert.NotNull(zip.GetEntry(ConfigExchange.ManifestEntry));
            Assert.NotNull(zip.GetEntry(ConfigExchange.ConfigEntry));
            using var reader = new StreamReader(zip.GetEntry(ConfigExchange.ManifestEntry)!.Open());
            string manifest = reader.ReadToEnd();
            Assert.Contains(ConfigExchange.PackageFormat, manifest);
            Assert.Contains("\"notes\"", manifest);
        }

        var imported = ConfigExchange.Import(path);
        Assert.Equal("Công việc", imported.Config.Boxes[0].Name);
        Assert.Equal(SimpleFences.Core.Graphics.GraphicsPreset.High, imported.Config.Settings.Graphics.Preset);
        Assert.Equal("Ctrl+Alt+K", imported.Config.Settings.QuickActionsHotkey.ToString());
        Assert.Equal("{\"notes\":[]}", imported.Parts["notes.json"]);
        Assert.NotNull(imported.CreatedAt);
    }

    [Fact]
    public void JsonExtension_StillWritesAPlainConfiguration()
    {
        string path = _temp.Combine("config.json");

        ConfigExchange.Export(SampleConfig(), path);

        Assert.StartsWith("{", File.ReadAllText(path).TrimStart());
        Assert.Equal("Công việc", ConfigExchange.Import(path).Config.Boxes[0].Name);
    }

    [Fact]
    public void Import_RejectsZipsThatAreNotABackup()
    {
        string noManifest = Zip("no-manifest.qebackup", ("config.json", "{}"));
        string otherFormat = Zip("other.qebackup", ("manifest.json", "{\"format\":\"something-else\",\"version\":1}"), ("config.json", "{}"));
        string newer = Zip("newer.qebackup", ("manifest.json", $"{{\"format\":\"{ConfigExchange.PackageFormat}\",\"version\":99}}"), ("config.json", "{}"));
        string brokenManifest = Zip("broken.qebackup", ("manifest.json", "{not json"), ("config.json", "{}"));
        string damaged = _temp.File("damaged.qebackup", "PK this is not really a zip");

        Assert.Throws<InvalidDataException>(() => ConfigExchange.Import(noManifest));
        Assert.Throws<InvalidDataException>(() => ConfigExchange.Import(otherFormat));
        Assert.Throws<InvalidDataException>(() => ConfigExchange.Import(newer));
        Assert.Throws<InvalidDataException>(() => ConfigExchange.Import(brokenManifest));
        Assert.Throws<InvalidDataException>(() => ConfigExchange.Import(damaged));
    }

    [Fact]
    public void Import_IgnoresUnknownNestedEntries()
    {
        string path = Zip("extra.qebackup",
            ("manifest.json", $"{{\"format\":\"{ConfigExchange.PackageFormat}\",\"version\":1}}"),
            ("config.json", "{}"),
            ("../evil.json", "{}"),
            ("folder/inner.json", "{}"),
            ("readme.txt", "hello"));

        var imported = ConfigExchange.Import(path);

        Assert.Empty(imported.Parts);
    }

    private string Zip(string name, params (string Entry, string Text)[] entries)
    {
        string path = _temp.Combine(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries)
        {
            using var stream = zip.CreateEntry(entry).Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }

        return path;
    }
}
