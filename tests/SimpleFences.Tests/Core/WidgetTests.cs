using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;
using SimpleFences.Core.Weather;
using SimpleFences.Core.Widgets;

namespace SimpleFences.Tests.Core;

public sealed class ReminderScheduleTests
{
    private static readonly DateTimeOffset Now = Local(2026, 10, 18, 9, 0);

    private static DateTimeOffset Local(int y, int mo, int d, int h, int mi, int s = 0)
    {
        var dt = new DateTime(y, mo, d, h, mi, s);
        return new DateTimeOffset(dt, TimeZoneInfo.Local.GetUtcOffset(dt));
    }

    private static ReminderModel At(DateTimeOffset due, ReminderRepeat repeat = ReminderRepeat.None, string text = "x") =>
        new() { Text = text, DueAt = due, Repeat = repeat };

    [Fact]
    public void DueNow_Fires_AndOneTimeReminderIsDone()
    {
        var reminders = new List<ReminderModel> { At(Now.AddSeconds(-30)), At(Now.AddMinutes(5)) };

        var result = ReminderSchedule.Process(reminders, Now);

        Assert.Single(result.Fired);
        Assert.Empty(result.Missed);
        Assert.True(reminders[0].Done);
        Assert.Null(reminders[0].MissedAt);
        Assert.False(reminders[1].Done);
    }

    [Fact]
    public void LongOverdue_IsMissed_NotFired()
    {
        var reminders = new List<ReminderModel> { At(Now.AddHours(-3)) };

        var result = ReminderSchedule.Process(reminders, Now);

        Assert.Empty(result.Fired);
        Assert.Single(result.Missed);
        Assert.Equal(Now.AddHours(-3), reminders[0].MissedAt);
        Assert.True(reminders[0].Done);
    }

    [Fact]
    public void RepeatingReminder_MissedForDays_IsAnnouncedOnce_AndMovesToTheNextFutureTime()
    {
        var reminder = At(Local(2026, 10, 15, 8, 0), ReminderRepeat.Daily);

        var result = ReminderSchedule.Process([reminder], Now);

        Assert.Single(result.Missed);
        Assert.False(reminder.Done);
        Assert.Equal(Local(2026, 10, 19, 8, 0), reminder.DueAt);
        Assert.Empty(ReminderSchedule.Process([reminder], Now.AddMinutes(1)).Missed); // not announced again
    }

    [Fact]
    public void ProcessingTwice_DoesNotAnnounceTwice()
    {
        var reminders = new List<ReminderModel> { At(Now.AddSeconds(-10)) };

        ReminderSchedule.Process(reminders, Now);
        var second = ReminderSchedule.Process(reminders, Now.AddSeconds(5));

        Assert.False(second.Changed);
    }

    [Fact]
    public void Weekdays_SkipTheWeekend()
    {
        var next = ReminderSchedule.Next(Local(2026, 10, 16, 8, 30), ReminderRepeat.Weekdays); // a Friday

        Assert.Equal(Local(2026, 10, 19, 8, 30), next);
        Assert.Equal(DayOfWeek.Monday, next.DayOfWeek);
    }

    [Fact]
    public void Monthly_KeepsTheTimeAndClampsTheDay()
    {
        Assert.Equal(Local(2027, 2, 28, 7, 0), ReminderSchedule.Next(Local(2027, 1, 31, 7, 0), ReminderRepeat.Monthly));
    }

    [Fact]
    public void Monthly_GoesBackToItsDayAfterAShortMonth()
    {
        var reminder = new ReminderModel { DueAt = Local(2027, 1, 31, 7, 0), Repeat = ReminderRepeat.Monthly, MonthDay = 31 };
        reminder.DueAt = ReminderSchedule.NextDue(reminder);
        Assert.Equal(Local(2027, 2, 28, 7, 0), reminder.DueAt);
        reminder.DueAt = ReminderSchedule.NextDue(reminder);
        Assert.Equal(Local(2027, 3, 31, 7, 0), reminder.DueAt);
    }

    [Fact]
    public void RepeatsFollowTheAppointmentNotTheEarlyReminder()
    {
        // Weekdays at 9:00, reminded a day before: the Friday appointment is reminded on Thursday, the next one (Monday)
        // on Sunday — not on Friday for a Saturday appointment.
        var reminder = new ReminderModel { DueAt = Local(2026, 10, 15, 9, 0), Repeat = ReminderRepeat.Weekdays, LeadMinutes = 1440 };
        Assert.Equal(DayOfWeek.Friday, reminder.EventAt.DayOfWeek);
        var check = ReminderSchedule.Process([reminder], Local(2026, 10, 15, 9, 0));
        Assert.Single(check.Fired);
        Assert.Equal(Local(2026, 10, 18, 9, 0), reminder.DueAt); // Sunday
        Assert.Equal(DayOfWeek.Monday, reminder.EventAt.DayOfWeek);
    }

    [Fact]
    public void NextWake_IsTheEarliestActiveReminder()
    {
        var done = At(Now.AddMinutes(1));
        done.Done = true;
        var reminders = new List<ReminderModel> { At(Now.AddHours(2)), done, At(Now.AddMinutes(30)) };

        Assert.Equal(Now.AddMinutes(30), ReminderSchedule.NextWake(reminders));
        Assert.Null(ReminderSchedule.NextWake([done]));
    }

    [Fact]
    public void Display_ShowsMissedFirst_AndDismissRemovesFinishedOnes()
    {
        var missed = At(Now.AddHours(-5), text: "missed");
        var coming = At(Now.AddHours(1), text: "coming");
        var reminders = new List<ReminderModel> { coming, missed };
        ReminderSchedule.Process(reminders, Now);

        Assert.Equal(["missed", "coming"], ReminderSchedule.ForDisplay(reminders).Select(r => r.Text));

        ReminderSchedule.Dismiss(reminders, missed.Id);
        Assert.Equal(["coming"], reminders.Select(r => r.Text));
    }

    [Theory]
    [InlineData("15m", 18, 9, 15)]
    [InlineData("1h", 18, 10, 0)]
    [InlineData("evening", 18, 20, 0)]
    [InlineData("tomorrow", 19, 9, 0)]
    public void QuickTimes(string choice, int day, int hour, int minute)
    {
        var at = ReminderSchedule.QuickTime(choice, Local(2026, 10, 18, 9, 0, 40));

        Assert.Equal(Local(2026, 10, day, hour, minute), at);
    }

    [Fact]
    public void Evening_AfterEightPm_IsTomorrowEvening()
    {
        Assert.Equal(Local(2026, 10, 19, 20, 0), ReminderSchedule.QuickTime("evening", Local(2026, 10, 18, 21, 0)));
    }

    [Fact]
    public void Documents_AreRepaired()
    {
        var reminders = new RemindersDocument
        {
            Reminders = [null!, new ReminderModel { Id = "same", Text = "a" }, new ReminderModel { Id = "same", Text = "b" }, new ReminderModel { Text = "  " }, new ReminderModel { Text = new string('x', 500) }],
        };
        var notes = new NotesDocument { Notes = [new NoteModel { Color = "rainbow", Text = new string('n', NoteModel.MaxLength + 5) }] };

        Assert.NotEmpty(reminders.Normalize());
        Assert.Equal(3, reminders.Reminders.Count);
        Assert.Equal(3, reminders.Reminders.Select(r => r.Id).Distinct().Count());
        Assert.Equal(ReminderModel.MaxTextLength, reminders.Reminders[2].Text.Length);
        Assert.NotEmpty(notes.Normalize());
        Assert.Equal("yellow", notes.Notes[0].Color);
        Assert.Equal(NoteModel.MaxLength, notes.Notes[0].Text.Length);
    }
}

public sealed class MetForecastTests
{
    private const string Sample = """
        {
          "type": "Feature",
          "properties": {
            "meta": { "updated_at": "2026-10-18T02:10:00Z" },
            "timeseries": [
              { "time": "2026-10-18T02:00:00Z", "data": { "instant": { "details": { "air_temperature": 24.1 } }, "next_1_hours": { "summary": { "symbol_code": "partlycloudy_night" } } } },
              { "time": "2026-10-18T03:00:00Z", "data": { "instant": { "details": { "air_temperature": 26.4 } }, "next_1_hours": { "summary": { "symbol_code": "rainshowers_day" } } } },
              { "time": "2026-10-18T09:00:00Z", "data": { "instant": { "details": { "air_temperature": 31.8 } }, "next_6_hours": { "summary": { "symbol_code": "heavyrainandthunder" } } } },
              { "time": "2026-10-19T12:00:00Z", "data": { "instant": { "details": { "air_temperature": 40.0 } } } }
            ]
          }
        }
        """;

    [Fact]
    public void Parse_PicksTheCurrentStep_AndTheNext24HoursRange()
    {
        var weather = MetForecast.Parse(Sample, new DateTimeOffset(2026, 10, 18, 3, 20, 0, TimeSpan.Zero));

        Assert.Equal(26.4, weather.Temperature);
        Assert.Equal(WeatherCondition.Rain, weather.Condition);
        Assert.False(weather.IsNight);
        Assert.Equal(31.8, weather.High); // the 40° step is more than 24 hours away
        Assert.Equal(26.4, weather.Low); // the 24.1° step is already more than an hour ago
        Assert.Equal(new DateTimeOffset(2026, 10, 18, 2, 10, 0, TimeSpan.Zero), weather.UpdatedAt);
    }

    [Fact]
    public void Parse_BeforeTheFirstStep_UsesTheFirstStep()
    {
        var weather = MetForecast.Parse(Sample, new DateTimeOffset(2026, 10, 18, 1, 0, 0, TimeSpan.Zero));

        Assert.Equal(24.1, weather.Temperature);
        Assert.True(weather.IsNight);
        Assert.Equal(WeatherCondition.PartlyCloudy, weather.Condition);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("""{ "properties": { "timeseries": [] } }""")]
    [InlineData("""{ "properties": { "timeseries": [ { "time": "2026-10-18T02:00:00Z", "data": { } } ] } }""")]
    public void Parse_RejectsUnusableResponses(string json)
    {
        Assert.Throws<FormatException>(() => MetForecast.Parse(json, DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("clearsky_day", WeatherCondition.Clear)]
    [InlineData("fair_night", WeatherCondition.PartlyCloudy)]
    [InlineData("partlycloudy_day", WeatherCondition.PartlyCloudy)]
    [InlineData("cloudy", WeatherCondition.Cloudy)]
    [InlineData("fog", WeatherCondition.Fog)]
    [InlineData("lightrain", WeatherCondition.Rain)]
    [InlineData("heavyrainshowers_polartwilight", WeatherCondition.Rain)]
    [InlineData("lightsleetshowers_day", WeatherCondition.Sleet)]
    [InlineData("snow", WeatherCondition.Snow)]
    [InlineData("rainandthunder", WeatherCondition.Thunder)]
    [InlineData("heavysnowshowersandthunder_night", WeatherCondition.Thunder)]
    [InlineData("", WeatherCondition.Unknown)]
    [InlineData("something-new", WeatherCondition.Unknown)]
    public void Symbols(string symbol, WeatherCondition expected)
    {
        Assert.Equal(expected, MetForecast.ConditionFromSymbol(symbol));
    }

    [Fact]
    public void Request_RoundsCoordinates_AndUsesInvariantNumbers()
    {
        var uri = MetForecast.RequestUri(new WeatherPlace("x", 21.028511, 105.804817));

        Assert.Equal("https://api.met.no/weatherapi/locationforecast/2.0/compact?lat=21.03&lon=105.8", uri.ToString());
    }

    [Fact]
    public void Fahrenheit()
    {
        Assert.Equal(212, MetForecast.Convert(100, TemperatureUnit.Fahrenheit));
        Assert.Equal(-40, MetForecast.Convert(-40, TemperatureUnit.Fahrenheit));
        Assert.Equal(21.5, MetForecast.Convert(21.5, TemperatureUnit.Celsius));
    }
}

public sealed class WeatherPlaceTests
{
    [Theory]
    [InlineData("ha noi", "Hà Nội")]
    [InlineData("HÀ NỘI", "Hà Nội")]
    [InlineData("sai gon", "TP. Hồ Chí Minh")]
    [InlineData("hcm", "TP. Hồ Chí Minh")]
    [InlineData("da nang", "Đà Nẵng")]
    [InlineData("dalat", "Đà Lạt")]
    [InlineData("tokyo", "Tokyo, JP")]
    [InlineData("bac kinh", "Bắc Kinh, CN")]
    public void Search_IgnoresAccentsAndCase(string query, string expected)
    {
        Assert.Equal(expected, WeatherPlaces.Search(query).First().Name);
    }

    [Fact]
    public void Search_NoMatch_IsEmpty_AndEmptyQueryListsVietnamFirst()
    {
        Assert.Empty(WeatherPlaces.Search("zzzz"));
        Assert.Equal("Hà Nội", WeatherPlaces.Search("").First().Name);
    }

    [Fact]
    public void EveryPlace_IsValid()
    {
        var all = WeatherPlaces.Search(null, 1000);

        Assert.Equal(WeatherPlaces.Count, all.Count);
        Assert.All(all, p => Assert.True(p.IsValid(), p.Name));
        Assert.Equal(all.Count, all.Select(p => p.Name).Distinct().Count());
    }

    [Theory]
    [InlineData("Đường Lê Lợi", "duong le loi")]
    [InlineData("  Ngân   sách—2026 ", "ngan sach 2026")]
    public void Normalize(string text, string expected)
    {
        Assert.Equal(expected, WeatherPlaces.Normalize(text));
    }
}

public sealed class WidgetLayoutTests
{
    [Fact]
    public void FreeSpot_AvoidsExistingRectangles_StartingTopRight()
    {
        var area = new PixelRect(0, 0, 1920, 1040);
        var first = LayoutMath.FindFreeSpot([], area, 260, 130, 24, 12);
        Assert.Equal(new PixelRect(1920 - 24 - 260, 24, 260, 130), first);

        var second = LayoutMath.FindFreeSpot([first], area, 260, 130, 24, 12);
        Assert.Equal(first.X, second.X);
        Assert.True(second.Y >= first.Bottom + 12);
    }

    [Fact]
    public void FullColumn_MovesLeft_AndAFullScreenCascades()
    {
        var area = new PixelRect(0, 0, 600, 400);
        var column = new PixelRect(316, 0, 284, 400);
        var spot = LayoutMath.FindFreeSpot([column], area, 260, 130, 24, 12);
        Assert.True(spot.Right <= column.X - 12);

        var full = LayoutMath.FindFreeSpot([area], area, 260, 130, 24, 12);
        Assert.True(full.X >= 0 && full.Bottom <= 400);
    }

    [Fact]
    public void Validator_RepairsWidgets()
    {
        var config = new AppConfig();
        config.Widgets.Add(null!);
        config.Widgets.Add(new WidgetModel { Id = "bad id!", Kind = WidgetKind.Note, NoteId = null, Bounds = new PixelRect(0, 0, 1, 1) });
        config.Widgets.Add(new WidgetModel { Kind = WidgetKind.Weather, Place = new WeatherPlace("x", 999, 0), Bounds = new PixelRect(0, 0, 300, 160) });
        config.Widgets.Add(new WidgetModel { Kind = (WidgetKind)42 });
        config.Settings.WeatherPlace = new WeatherPlace("", 1, 1);

        var fixes = ConfigValidator.Normalize(config);

        Assert.Equal(2, config.Widgets.Count);
        Assert.True(ConfigValidator.IsValidId(config.Widgets[0].Id));
        Assert.True(ConfigValidator.IsValidId(config.Widgets[0].NoteId));
        Assert.True(config.Widgets[0].Bounds.Width >= WidgetModel.MinimumSize(WidgetKind.Note).Width / 2);
        Assert.Null(config.Widgets[1].Place);
        Assert.Null(config.Settings.WeatherPlace);
        Assert.NotEmpty(fixes);
    }

    [Fact]
    public void Clone_CopiesWidgets()
    {
        var config = new AppConfig();
        config.Widgets.Add(new WidgetModel { Kind = WidgetKind.Clock, ShowSeconds = true });

        var copy = config.Clone();
        copy.Widgets[0].ShowSeconds = false;

        Assert.True(config.Widgets[0].ShowSeconds);
    }
}
