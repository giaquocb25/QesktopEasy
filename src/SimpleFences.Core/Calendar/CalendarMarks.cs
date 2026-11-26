using System.Globalization;

namespace SimpleFences.Core.Calendar;

/// <summary>A day the user marked on the calendar: a colour, an optional note, optionally announced as important.</summary>
public sealed class DayMark
{
    public const int MaxNoteLength = 300;

    /// <summary>Colours offered for marks (name → colour).</summary>
    public static readonly IReadOnlyList<(string Name, string Color)> Palette =
    [
        ("red", "#E5484D"),
        ("orange", "#F08C2B"),
        ("yellow", "#E2B714"),
        ("green", "#30A46C"),
        ("blue", "#3E8EED"),
        ("purple", "#8E4EC6"),
    ];

    /// <summary>yyyy-MM-dd.</summary>
    public string Date { get; set; } = string.Empty;

    public string Color { get; set; } = "red";

    public string Note { get; set; } = string.Empty;

    /// <summary>Repeats every year on the same solar date (birthdays, anniversaries).</summary>
    public bool Yearly { get; set; }

    /// <summary>Repeats every year on the same lunar date (đám giỗ, ngày cúng).</summary>
    public bool YearlyLunar { get; set; }

    public static string Key(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [System.Text.Json.Serialization.JsonIgnore]
    public DateOnly? ParsedDate =>
        DateOnly.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>True when the mark applies to <paramref name="date"/> (the exact date or a yearly repeat).</summary>
    public bool AppliesTo(DateOnly date)
    {
        if (ParsedDate is not { } own)
        {
            return false;
        }

        if (own == date)
        {
            return true;
        }

        if (date < own)
        {
            return false;
        }

        if (Yearly && own.Month == date.Month && (own.Day == date.Day || (own.Month == 2 && own.Day == 29 && date.Day == 28 && !DateTime.IsLeapYear(date.Year))))
        {
            return true;
        }

        if (YearlyLunar)
        {
            var a = LunarCalendar.FromSolar(own);
            var b = LunarCalendar.FromSolar(date);
            return a.Month == b.Month && a.Day == b.Day && !b.IsLeapMonth;
        }

        return false;
    }

    public static string ColorValue(string name) =>
        Palette.FirstOrDefault(p => p.Name == name).Color ?? Palette[0].Color;

    public DayMark Clone() => (DayMark)MemberwiseClone();
}

/// <summary>Contents of calendar.json.</summary>
public sealed class CalendarDocument
{
    public int SchemaVersion { get; set; } = 1;

    public List<DayMark> Marks { get; set; } = [];

    /// <summary>The last day (yyyy-MM-dd) whose holidays and marked days were announced.</summary>
    public string? LastAnnounced { get; set; }

    public IEnumerable<DayMark> MarksFor(DateOnly date) => Marks.Where(m => m.AppliesTo(date));

    /// <summary>Sets or replaces the mark that starts on <paramref name="date"/>.</summary>
    public DayMark SetMark(DateOnly date, string color, string? note = null)
    {
        string key = DayMark.Key(date);
        var mark = Marks.FirstOrDefault(m => m.Date == key);
        if (mark is null)
        {
            mark = new DayMark { Date = key };
            Marks.Add(mark);
        }

        mark.Color = DayMark.Palette.Any(p => p.Name == color) ? color : DayMark.Palette[0].Name;
        if (note is not null)
        {
            mark.Note = note.Length > DayMark.MaxNoteLength ? note[..DayMark.MaxNoteLength] : note;
        }

        return mark;
    }

    /// <summary>Removes every mark shown on <paramref name="date"/> (a yearly one too).</summary>
    public int RemoveMarks(DateOnly date) => Marks.RemoveAll(m => m.AppliesTo(date));

    public IReadOnlyList<string> Normalize()
    {
        var fixes = new List<string>();
        Marks ??= [];
        int before = Marks.Count;
        Marks = Marks.Where(m => m is not null && m.ParsedDate is not null)
            .GroupBy(m => m.Date, StringComparer.Ordinal)
            .Select(g => g.Last())
            .ToList();
        if (Marks.Count != before)
        {
            fixes.Add("calendar marks");
        }

        foreach (var mark in Marks)
        {
            mark.Note ??= string.Empty;
            if (mark.Note.Length > DayMark.MaxNoteLength)
            {
                mark.Note = mark.Note[..DayMark.MaxNoteLength];
                fixes.Add("mark note too long");
            }

            if (DayMark.Palette.All(p => p.Name != mark.Color))
            {
                mark.Color = DayMark.Palette[0].Name;
                fixes.Add("mark colour");
            }
        }

        return fixes;
    }
}

/// <summary>What the calendar says about a day: used by the widget, the note calendar and the daily announcement.</summary>
public sealed record CalendarDayInfo(DateOnly Date, LunarDate Lunar, IReadOnlyList<Holiday> Holidays, IReadOnlyList<DayMark> Marks)
{
    public static CalendarDayInfo For(DateOnly date, Faith faith, CalendarDocument? marks) =>
        new(date, LunarCalendar.FromSolar(date), Calendar.Holidays.For(date, faith), marks?.MarksFor(date).ToList() ?? []);

    public bool IsImportant => Holidays.Any(h => h.IsMajor) || Marks.Count > 0;

    /// <summary>Things to announce on the day: major holidays and the user's marks.</summary>
    public IReadOnlyList<string> Announcements(bool vietnamese) =>
        Holidays.Where(h => h.IsMajor).Select(h => h.Name(vietnamese))
            .Concat(Marks.Select(m => m.Note.Length > 0 ? m.Note : (vietnamese ? "Ngày đã đánh dấu" : "Marked day")))
            .ToList();
}
