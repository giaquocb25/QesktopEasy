using SimpleFences.Core.Calendar;
using SimpleFences.Core.Widgets;

namespace SimpleFences.Tests.Core;

public sealed class CalendarTests
{
    [Theory]
    [InlineData(2023, 1, 22)]
    [InlineData(2024, 2, 10)]
    [InlineData(2025, 1, 29)]
    [InlineData(2026, 2, 17)]
    [InlineData(1985, 1, 21)] // Vietnam (UTC+7) differs from China here
    [InlineData(2007, 2, 17)] // and here
    public void LunarNewYearMatchesTheVietnameseCalendar(int y, int m, int d)
    {
        var tet = new DateOnly(y, m, d);
        Assert.Equal(new LunarDate(1, 1, y, false), LunarCalendar.FromSolar(tet));
        Assert.Equal(tet, LunarCalendar.ToSolar(1, 1, y));
        Assert.Equal(12, LunarCalendar.FromSolar(tet.AddDays(-1)).Month);
    }

    [Fact]
    public void LeapMonthsAreRecognised()
    {
        // 2023 has a leap 2nd month starting 22 March; 2025 a leap 6th month starting 25 July.
        Assert.Equal(new LunarDate(1, 2, 2023, true), LunarCalendar.FromSolar(new DateOnly(2023, 3, 22)));
        Assert.Equal(new DateOnly(2023, 3, 22), LunarCalendar.ToSolar(1, 2, 2023, leapMonth: true));
        Assert.Equal(new LunarDate(1, 6, 2025, true), LunarCalendar.FromSolar(new DateOnly(2025, 7, 25)));
        Assert.Null(LunarCalendar.ToSolar(1, 3, 2023, leapMonth: true)); // month 3 is not the leap month in 2023
        Assert.Null(LunarCalendar.ToSolar(1, 5, 2024, leapMonth: true)); // 2024 has no leap month
    }

    [Fact]
    public void EveryDayRoundTripsForTenYears()
    {
        for (var day = new DateOnly(2020, 1, 1); day < new DateOnly(2030, 1, 1); day = day.AddDays(1))
        {
            var lunar = LunarCalendar.FromSolar(day);
            Assert.Equal(day, LunarCalendar.ToSolar(lunar.Day, lunar.Month, lunar.Year, lunar.IsLeapMonth));
            Assert.InRange(lunar.Day, 1, 30);
        }
    }

    [Fact]
    public void NamesFollowTheSexagenaryCycle()
    {
        Assert.Equal("Giáp Thìn", LunarCalendar.YearName(2024));
        Assert.Equal("Ất Tỵ", LunarCalendar.YearName(2025));
        Assert.Equal("Bính Ngọ", LunarCalendar.YearName(2026));
        Assert.Equal("Mậu Ngọ", LunarCalendar.DayName(new DateOnly(2000, 1, 1)));
    }

    [Theory]
    [InlineData(2024, 3, 31)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 5)]
    public void EasterDates(int y, int m, int d) => Assert.Equal(new DateOnly(y, m, d), Holidays.Easter(y));

    [Fact]
    public void NationalHolidaysAreShownForEveryFaith()
    {
        foreach (var faith in Enum.GetValues<Faith>())
        {
            Assert.Contains(Holidays.For(new DateOnly(2025, 9, 2), faith), h => h.Key == "national" && h.IsMajor);
            Assert.Contains(Holidays.For(new DateOnly(2025, 1, 29), faith), h => h.Key == "tet1");
            Assert.Contains(Holidays.For(new DateOnly(2025, 4, 7), faith), h => h.Key == "hungkings"); // 10/3 âm lịch
            Assert.Contains(Holidays.For(new DateOnly(2025, 1, 28), faith), h => h.Key == "giaothua");
        }
    }

    [Fact]
    public void EachFaithGetsItsOwnFeasts()
    {
        var christmas = new DateOnly(2025, 12, 25);
        var vesak = LunarCalendar.ToSolar(15, 4, 2025)!.Value;
        Assert.Contains(Holidays.For(christmas, Faith.Catholic), h => h.Key == "christmas");
        Assert.Contains(Holidays.For(new DateOnly(2025, 4, 20), Faith.Catholic), h => h.Key == "easter");
        Assert.Contains(Holidays.For(new DateOnly(2025, 11, 24), Faith.Catholic), h => h.Key == "vnmartyrs");
        Assert.DoesNotContain(Holidays.For(vesak, Faith.Catholic), h => h.Key == "phatdan");
        Assert.Contains(Holidays.For(vesak, Faith.Buddhist), h => h.Key == "phatdan");
        Assert.Contains(Holidays.For(new DateOnly(2025, 4, 18), Faith.Protestant), h => h.Key == "goodfriday");
        Assert.Contains(Holidays.For(LunarCalendar.ToSolar(18, 5, 2025)!.Value, Faith.HoaHao), h => h.Key == "khaidao_hh");
        Assert.Contains(Holidays.For(LunarCalendar.ToSolar(9, 1, 2025)!.Value, Faith.CaoDai), h => h.Key == "chiton");
        Assert.False(Holidays.ShowsLunar(Faith.Catholic));
        Assert.True(Holidays.ShowsLunar(Faith.Buddhist));
    }

    [Fact]
    public void MarksRepeatYearlyOnSolarOrLunarDates()
    {
        var doc = new CalendarDocument();
        var birthday = doc.SetMark(new DateOnly(2024, 6, 10), "blue", "Sinh nhật");
        birthday.Yearly = true;
        var gio = doc.SetMark(LunarCalendar.ToSolar(5, 3, 2024)!.Value, "purple", "Giỗ ông");
        gio.YearlyLunar = true;

        Assert.Single(doc.MarksFor(new DateOnly(2026, 6, 10)));
        Assert.Empty(doc.MarksFor(new DateOnly(2023, 6, 10))); // not before it was set
        Assert.Contains(doc.MarksFor(LunarCalendar.ToSolar(5, 3, 2026)!.Value), m => m.Note == "Giỗ ông");
        Assert.True(CalendarDayInfo.For(new DateOnly(2027, 6, 10), Faith.General, doc).IsImportant);

        Assert.Equal(1, doc.RemoveMarks(new DateOnly(2026, 6, 10)));
        Assert.Single(doc.Marks);
    }

    [Fact]
    public void DamagedCalendarFileIsRepaired()
    {
        var doc = new CalendarDocument
        {
            Marks = [new DayMark { Date = "nope" }, new DayMark { Date = "2025-01-01", Color = "pink", Note = new string('x', 999) }],
        };
        Assert.NotEmpty(doc.Normalize());
        var mark = Assert.Single(doc.Marks);
        Assert.Equal("red", mark.Color);
        Assert.Equal(DayMark.MaxNoteLength, mark.Note.Length);
    }

    [Fact]
    public void ReminderLeadTimeMovesTheAlertNotTheAppointment()
    {
        var at = new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(7));
        var reminder = new ReminderModel { Text = "Họp", DueAt = at.AddMinutes(-15), LeadMinutes = 15 };
        Assert.Equal(at, reminder.EventAt);

        var doc = new RemindersDocument { Reminders = [new ReminderModel { Text = "x", LeadMinutes = -4 }] };
        doc.Normalize();
        Assert.Equal(0, doc.Reminders[0].LeadMinutes);
    }
}
