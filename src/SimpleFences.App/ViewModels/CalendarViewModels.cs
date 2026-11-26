using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleFences.App.Infrastructure;
using SimpleFences.App.Localization;
using SimpleFences.Core.Calendar;
using SimpleFences.Core.Widgets;

namespace SimpleFences.App.ViewModels;

/// <summary>One cell of the month grid.</summary>
public sealed partial class CalendarDayViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public CalendarDayViewModel(CalendarDayInfo info, bool inMonth, bool showLunar, bool vietnamese)
    {
        Info = info;
        Date = info.Date;
        InMonth = inMonth;
        IsToday = info.Date == DateOnly.FromDateTime(DateTime.Today);
        IsSunday = info.Date.DayOfWeek == DayOfWeek.Sunday;
        SolarText = info.Date.Day.ToString(CultureInfo.InvariantCulture);
        var lunar = info.Lunar;
        LunarText = !showLunar ? string.Empty
            : lunar.Day == 1 || info.Date.Day == 1 ? $"{lunar.Day}/{lunar.Month}{(lunar.IsLeapMonth ? "N" : string.Empty)}"
            : lunar.Day.ToString(CultureInfo.InvariantCulture);
        IsLunarFirst = showLunar && (lunar.Day == 1 || lunar.Day == 15);
        IsMajorHoliday = info.Holidays.Any(h => h.IsMajor);
        HasHoliday = info.Holidays.Count > 0;
        var mark = info.Marks.FirstOrDefault();
        MarkBrush = mark is null ? null : ThemeInfo.Brush(ThemeInfo.ParseColor(DayMark.ColorValue(mark.Color), 0.85));
        var lines = new List<string>
        {
            info.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
                + (showLunar ? "  ·  " + Loc.F("Calendar_LunarShort", lunar.Day, lunar.Month + (lunar.IsLeapMonth ? "N" : string.Empty)) : string.Empty),
        };
        lines.AddRange(info.Holidays.Select(h => "• " + h.Name(vietnamese)));
        lines.AddRange(info.Marks.Where(m => m.Note.Length > 0).Select(m => "★ " + m.Note));
        ToolTip = string.Join("\n", lines);
        HolidayText = string.Join("\n", info.Holidays.OrderByDescending(h => h.IsMajor).Select(h => h.Name(vietnamese)));
        MarkText = string.Join("\n", info.Marks.Where(m => m.Note.Length > 0).Select(m => "★ " + m.Note));
    }

    /// <summary>Full names of the day's holidays (major first), written in the cell when the calendar is large.</summary>
    public string HolidayText { get; }

    /// <summary>The user's notes on the day, written in the cell when the calendar is large.</summary>
    public string MarkText { get; }

    public bool HasHolidayText => HolidayText.Length > 0;

    public bool HasMarkText => MarkText.Length > 0;

    public CalendarDayInfo Info { get; }

    public DateOnly Date { get; }

    public string SolarText { get; }

    public string LunarText { get; }

    public bool ShowLunar => LunarText.Length > 0;

    public bool InMonth { get; }

    public bool IsToday { get; }

    public bool IsSunday { get; }

    /// <summary>Lunar day 1 or 15 (mùng 1, rằm): the lunar number is emphasised.</summary>
    public bool IsLunarFirst { get; }

    public bool IsMajorHoliday { get; }

    public bool HasHoliday { get; }

    public Brush? MarkBrush { get; }

    public bool IsMarked => MarkBrush is not null;

    public string ToolTip { get; }
}

/// <summary>
/// A month grid with solar and (depending on the faith) lunar dates, holidays and the user's marks, plus the details of
/// the selected day. Shared by the Calendar widget and the calendar shown inside a note.
/// </summary>
public sealed partial class MonthCalendarViewModel : ObservableObject
{
    private readonly Func<CalendarDocument> _marks;
    private readonly Func<Faith> _faith;
    private DateOnly _month;
    private DateOnly _selected;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _selectedTitle = string.Empty;

    [ObservableProperty]
    private string _selectedLunar = string.Empty;

    [ObservableProperty]
    private string _selectedDetails = string.Empty;

    [ObservableProperty]
    private bool _hasDetails;

    /// <summary>The widget is large enough to write each day's holidays in full inside its cell.</summary>
    [ObservableProperty]
    private bool _showNamesInCells;

    /// <summary>Smallest cell (DIPs) that has room for holiday names.</summary>
    public const double NamesMinCellWidth = 60, NamesMinCellHeight = 54;

    public MonthCalendarViewModel(Func<CalendarDocument> marks, Func<Faith> faith)
    {
        _marks = marks;
        _faith = faith;
        var today = DateOnly.FromDateTime(DateTime.Today);
        _month = new DateOnly(today.Year, today.Month, 1);
        _selected = today;
        Refresh();
    }

    /// <summary>A day was clicked (the note calendar writes the date into the note).</summary>
    public event Action<CalendarDayViewModel>? DayClicked;

    public ObservableCollection<CalendarDayViewModel> Days { get; } = [];

    /// <summary>Monday first, as Vietnamese calendars are printed.</summary>
    public IReadOnlyList<string> WeekDays { get; } = Loc.T("Calendar_WeekDays").Split(',');

    public DateOnly SelectedDate => _selected;

    /// <summary>False for the small calendar inside a note: no details under the grid.</summary>
    public bool ShowDetails { get; init; } = true;

    public bool ShowLunar => Holidays.ShowsLunar(_faith());

    /// <summary>The month grid was laid out with cells of this size.</summary>
    /// <remarks>Switching off needs the cells a little smaller than switching on: the details under the grid get taller with
    /// names shown, which makes the cells smaller, and must not flip the names back off.</remarks>
    public void SetCellSize(double width, double height)
    {
        double slack = ShowNamesInCells ? 8 : 0;
        ShowNamesInCells = ShowDetails && width >= NamesMinCellWidth - slack / 2 && height >= NamesMinCellHeight - slack;
    }

    private static bool Vietnamese => Loc.Culture.TwoLetterISOLanguageName == "vi";

    public void Refresh()
    {
        var faith = _faith();
        bool lunar = Holidays.ShowsLunar(faith);
        var marks = _marks();
        int offset = ((int)_month.DayOfWeek + 6) % 7; // Monday = 0
        var first = _month.AddDays(-offset);
        Days.Clear();
        for (int i = 0; i < 42; i++)
        {
            var date = first.AddDays(i);
            var day = new CalendarDayViewModel(CalendarDayInfo.For(date, faith, marks), date.Month == _month.Month, lunar, Vietnamese)
            {
                IsSelected = date == _selected,
            };
            Days.Add(day);
        }

        var culture = Loc.Culture;
        Title = Loc.F("Calendar_MonthTitle", Vietnamese ? _month.Month.ToString(CultureInfo.InvariantCulture) : culture.DateTimeFormat.GetMonthName(_month.Month), _month.Year);
        if (lunar)
        {
            var a = LunarCalendar.FromSolar(_month);
            var b = LunarCalendar.FromSolar(_month.AddMonths(1).AddDays(-1));
            Subtitle = a.Month == b.Month
                ? Loc.F("Calendar_LunarMonthOne", a.Month, LunarCalendar.YearName(a.Year))
                : Loc.F("Calendar_LunarMonthTwo", a.Month, b.Month, LunarCalendar.YearName(b.Year));
        }
        else
        {
            Subtitle = Loc.T("Calendar_Faith_" + faith);
        }

        UpdateDetails();
        OnPropertyChanged(nameof(ShowLunar));
    }

    [RelayCommand]
    private void Previous()
    {
        _month = _month.AddMonths(-1);
        Refresh();
    }

    [RelayCommand]
    private void Next()
    {
        _month = _month.AddMonths(1);
        Refresh();
    }

    [RelayCommand]
    private void Today()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        _month = new DateOnly(today.Year, today.Month, 1);
        _selected = today;
        Refresh();
    }

    [RelayCommand]
    private void Select(CalendarDayViewModel? day)
    {
        if (day is null)
        {
            return;
        }

        if (!day.InMonth)
        {
            _month = new DateOnly(day.Date.Year, day.Date.Month, 1);
            _selected = day.Date;
            Refresh();
        }
        else
        {
            _selected = day.Date;
            foreach (var d in Days)
            {
                d.IsSelected = d.Date == _selected;
            }

            UpdateDetails();
        }

        DayClicked?.Invoke(Days.First(d => d.Date == _selected));
    }

    /// <summary>A line written into a note for a day: "📅 Thứ Sáu 06/11/2026 (17/9 Bính Ngọ): ".</summary>
    public static string NoteLine(CalendarDayViewModel day, bool showLunar)
    {
        string weekday = Loc.Culture.DateTimeFormat.GetDayName(day.Date.DayOfWeek);
        string text = "📅 " + char.ToUpper(weekday[0], Loc.Culture) + weekday[1..] + " " + day.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        if (showLunar)
        {
            var l = day.Info.Lunar;
            text += $" ({l.Day}/{l.Month}{(l.IsLeapMonth ? "N" : string.Empty)} {LunarCalendar.YearName(l.Year)})";
        }

        return text + ": ";
    }

    private void UpdateDetails()
    {
        var faith = _faith();
        var info = CalendarDayInfo.For(_selected, faith, _marks());
        string weekday = Loc.Culture.DateTimeFormat.GetDayName(_selected.DayOfWeek);
        SelectedTitle = char.ToUpper(weekday[0], Loc.Culture) + weekday[1..] + ", " + _selected.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        if (Holidays.ShowsLunar(faith))
        {
            var l = info.Lunar;
            SelectedLunar = Loc.F("Calendar_LunarLong", l.Day, l.Month + (l.IsLeapMonth ? " (" + Loc.T("Calendar_Leap") + ")" : string.Empty),
                LunarCalendar.YearName(l.Year), LunarCalendar.DayName(_selected));
        }
        else
        {
            SelectedLunar = string.Empty;
        }

        var lines = info.Holidays.Select(h => "• " + h.Name(Vietnamese))
            .Concat(info.Marks.Select(m => "★ " + (m.Note.Length > 0 ? m.Note : Loc.T("Calendar_Marked"))
                + (m.Yearly ? " (" + Loc.T("Calendar_YearlyShort") + ")" : m.YearlyLunar ? " (" + Loc.T("Calendar_YearlyLunarShort") + ")" : string.Empty)))
            .ToList();
        SelectedDetails = string.Join("\n", lines);
        HasDetails = lines.Count > 0;
    }
}

public sealed partial class CalendarWidgetViewModel : WidgetViewModel
{
    public CalendarWidgetViewModel(WidgetModel model, Func<CalendarDocument> marks, Func<Faith> faith)
        : base(model)
    {
        Calendar = new MonthCalendarViewModel(marks, faith);
    }

    public MonthCalendarViewModel Calendar { get; }
}
