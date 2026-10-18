using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;
using SimpleFences.Core.Widgets;
using SimpleFences.Storage;

namespace SimpleFences.Tests.Storage;

public sealed class DocumentStoreTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    private AppPaths Paths() => new(_temp.Path);

    [Fact]
    public void MissingFile_LoadsEmpty()
    {
        var load = WidgetDataFiles.Notes(Paths()).Load();

        Assert.Empty(load.Value.Notes);
        Assert.False(load.Recovered);
    }

    [Fact]
    public void SaveAndLoad_RoundTrip_KeepsThePreviousVersionAsBackup()
    {
        var store = WidgetDataFiles.Reminders(Paths());
        var due = new DateTimeOffset(2026, 12, 24, 19, 0, 0, TimeSpan.FromHours(7));
        store.Save(new RemindersDocument { Reminders = [new ReminderModel { Text = "Mua quà", DueAt = due, Repeat = ReminderRepeat.Weekly }] });
        store.Save(new RemindersDocument { Reminders = [new ReminderModel { Text = "Gọi điện", DueAt = due }] });

        var load = store.Load();

        Assert.Equal("Gọi điện", load.Value.Reminders.Single().Text);
        Assert.Equal(due, load.Value.Reminders[0].DueAt);
        var previous = store.Deserialize(File.ReadAllText(store.BackupPath));
        Assert.Equal("Mua quà", previous.Reminders.Single().Text);
        Assert.Equal(ReminderRepeat.Weekly, previous.Reminders[0].Repeat);
        Assert.Contains("\"repeat\": \"Weekly\"", File.ReadAllText(store.BackupPath)); // enums as names
    }

    [Fact]
    public void DamagedFile_IsSetAside_NeverOverwritten_AndTheBackupIsUsed()
    {
        var store = WidgetDataFiles.Notes(Paths());
        store.Save(new NotesDocument { Notes = [new NoteModel { Text = "bản cũ" }] });
        store.Save(new NotesDocument { Notes = [new NoteModel { Text = "bản mới" }] });
        File.WriteAllText(store.Path, "{ this is broken");

        var load = store.Load();

        Assert.True(load.Recovered);
        Assert.Equal("bản cũ", load.Value.Notes.Single().Text);
        var damaged = Directory.GetFiles(_temp.Path, "notes.json.damaged-*");
        Assert.Single(damaged);
        Assert.Equal("{ this is broken", File.ReadAllText(damaged[0]));
    }

    [Fact]
    public void WidgetsAndWeatherSettings_SurviveTheConfigFile()
    {
        var paths = Paths();
        var store = new ConfigStore(paths);
        var config = new AppConfig();
        config.Settings.WeatherPlace = new WeatherPlace("Đà Lạt", 11.94, 108.44);
        config.Settings.TemperatureUnit = TemperatureUnit.Fahrenheit;
        config.Widgets.Add(new WidgetModel { Kind = WidgetKind.Weather, Place = config.Settings.WeatherPlace, Bounds = new PixelRect(10, 20, 270, 160) });
        config.Widgets.Add(new WidgetModel { Kind = WidgetKind.Note, NoteId = "abcd1234", Bounds = new PixelRect(10, 200, 260, 230) });

        store.Save(config);
        var loaded = store.Load().Config;

        Assert.Equal(config.Settings.WeatherPlace, loaded.Settings.WeatherPlace);
        Assert.Equal(TemperatureUnit.Fahrenheit, loaded.Settings.TemperatureUnit);
        Assert.Equal(2, loaded.Widgets.Count);
        Assert.Equal(new PixelRect(10, 20, 270, 160), loaded.Widgets[0].Bounds);
        Assert.Equal("abcd1234", loaded.Widgets[1].NoteId);
    }

    [Fact]
    public void OldConfigWithoutWidgets_LoadsWithNone()
    {
        var paths = Paths();
        File.WriteAllText(paths.ConfigFile, "{ \"schemaVersion\": 1, \"settings\": { \"firstRunCompleted\": true }, \"boxes\": [] }");

        var loaded = new ConfigStore(paths).Load().Config;

        Assert.Empty(loaded.Widgets);
        Assert.Null(loaded.Settings.WeatherPlace);
    }
}
