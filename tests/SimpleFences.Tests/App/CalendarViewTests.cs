using SimpleFences.App.ViewModels;
using SimpleFences.Core.Calendar;

namespace SimpleFences.Tests.App;

public sealed class CalendarViewTests
{
    [Fact]
    public void LargeCellsShowHolidayNamesWithoutFlickering()
    {
        var calendar = new MonthCalendarViewModel(() => new CalendarDocument(), () => Faith.General);
        calendar.SetCellSize(44, 40); // default widget size
        Assert.False(calendar.ShowNamesInCells);
        calendar.SetCellSize(70, 62);
        Assert.True(calendar.ShowNamesInCells);
        // The details under the grid grow when names show, cells get a little smaller: names stay.
        calendar.SetCellSize(MonthCalendarViewModel.NamesMinCellWidth - 2, MonthCalendarViewModel.NamesMinCellHeight - 5);
        Assert.True(calendar.ShowNamesInCells);
        calendar.SetCellSize(50, 44);
        Assert.False(calendar.ShowNamesInCells);

        // The small calendar inside a note never writes names.
        var inNote = new MonthCalendarViewModel(() => new CalendarDocument(), () => Faith.General) { ShowDetails = false };
        inNote.SetCellSize(100, 100);
        Assert.False(inNote.ShowNamesInCells);
    }

    [Fact]
    public void ADayCarriesItsHolidaysInFull()
    {
        var info = CalendarDayInfo.For(new DateOnly(2026, 9, 2), Faith.General, null);
        var day = new CalendarDayViewModel(info, inMonth: true, showLunar: true, vietnamese: true);
        Assert.True(day.HasHolidayText);
        Assert.Equal(string.Join("\n", info.Holidays.OrderByDescending(h => h.IsMajor).Select(h => h.NameVi)), day.HolidayText);
        Assert.Contains("Quốc khánh", day.HolidayText);

        var ordinary = new CalendarDayViewModel(CalendarDayInfo.For(new DateOnly(2026, 9, 8), Faith.Catholic, null), true, false, true);
        Assert.False(ordinary.HasMarkText);
    }
}
