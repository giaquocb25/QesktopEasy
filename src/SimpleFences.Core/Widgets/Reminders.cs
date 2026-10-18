namespace SimpleFences.Core.Widgets;

public enum ReminderRepeat
{
    None,
    Daily,
    Weekdays,
    Weekly,
    Monthly,
}

public sealed class ReminderModel
{
    public const int MaxTextLength = 200;

    public string Id { get; set; } = WidgetModel.NewId();

    public string Text { get; set; } = string.Empty;

    /// <summary>Next time to remind (local time with its offset).</summary>
    public DateTimeOffset DueAt { get; set; }

    public ReminderRepeat Repeat { get; set; }

    /// <summary>A one-time reminder that has gone off (or was missed).</summary>
    public bool Done { get; set; }

    /// <summary>When it should have gone off while Qesktop Easy was not running or the PC was asleep; shown until dismissed.</summary>
    public DateTimeOffset? MissedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public ReminderModel Clone() => (ReminderModel)MemberwiseClone();
}

/// <summary>Contents of reminders.json.</summary>
public sealed class RemindersDocument
{
    public int SchemaVersion { get; set; } = 1;

    public List<ReminderModel> Reminders { get; set; } = [];

    public IReadOnlyList<string> Normalize()
    {
        var fixes = new List<string>();
        Reminders ??= [];
        int before = Reminders.Count;
        Reminders = Reminders.Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Text)).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reminder in Reminders)
        {
            if (string.IsNullOrWhiteSpace(reminder.Id) || !seen.Add(reminder.Id))
            {
                reminder.Id = WidgetModel.NewId();
                seen.Add(reminder.Id);
                fixes.Add("reminder id");
            }

            if (reminder.Text.Length > ReminderModel.MaxTextLength)
            {
                reminder.Text = reminder.Text[..ReminderModel.MaxTextLength];
                fixes.Add("reminder too long");
            }

            if (!Enum.IsDefined(reminder.Repeat))
            {
                reminder.Repeat = ReminderRepeat.None;
                fixes.Add("reminder repeat");
            }
        }

        if (Reminders.Count != before)
        {
            fixes.Add("empty reminder entries");
        }

        return fixes;
    }
}

/// <summary>What a check found: reminders to announce now, and ones missed while the app was off or the PC slept.</summary>
public sealed record ReminderCheck(IReadOnlyList<ReminderModel> Fired, IReadOnlyList<ReminderModel> Missed)
{
    public bool Changed => Fired.Count > 0 || Missed.Count > 0;
}

/// <summary>
/// Reminder timing, without timers: the app asks for the next wake-up time and checks when it comes (or after
/// sleep, a clock change or a restart). A reminder late by more than <see cref="Grace"/> counts as missed and is
/// announced once as such; a repeating reminder then moves on to its next future time instead of firing for
/// every occurrence that was skipped.
/// </summary>
public static class ReminderSchedule
{
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(2);

    /// <summary>The occurrence after <paramref name="due"/> (calendar arithmetic in local time).</summary>
    public static DateTimeOffset Next(DateTimeOffset due, ReminderRepeat repeat)
    {
        var local = due.ToLocalTime().DateTime;
        var next = repeat switch
        {
            ReminderRepeat.Daily => local.AddDays(1),
            ReminderRepeat.Weekly => local.AddDays(7),
            ReminderRepeat.Monthly => local.AddMonths(1),
            ReminderRepeat.Weekdays => NextWeekday(local),
            _ => local,
        };
        return new DateTimeOffset(DateTime.SpecifyKind(next, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(next));
    }

    /// <summary>First occurrence strictly after <paramref name="now"/>.</summary>
    public static DateTimeOffset NextAfter(DateTimeOffset due, ReminderRepeat repeat, DateTimeOffset now)
    {
        if (repeat == ReminderRepeat.None)
        {
            return due;
        }

        var next = due;
        for (int guard = 0; next <= now && guard < 5000; guard++)
        {
            next = Next(next, repeat);
        }

        return next;
    }

    public static bool IsActive(ReminderModel reminder) => !reminder.Done;

    /// <summary>Handles every reminder that is due at <paramref name="now"/>; changes the models.</summary>
    public static ReminderCheck Process(IList<ReminderModel> reminders, DateTimeOffset now)
    {
        var fired = new List<ReminderModel>();
        var missed = new List<ReminderModel>();
        foreach (var reminder in reminders)
        {
            if (!IsActive(reminder) || reminder.DueAt > now)
            {
                continue;
            }

            if (now - reminder.DueAt <= Grace)
            {
                fired.Add(reminder);
            }
            else
            {
                reminder.MissedAt = reminder.DueAt;
                missed.Add(reminder);
            }

            if (reminder.Repeat == ReminderRepeat.None)
            {
                reminder.Done = true;
            }
            else
            {
                reminder.DueAt = NextAfter(reminder.DueAt, reminder.Repeat, now);
            }
        }

        return new ReminderCheck(fired, missed);
    }

    /// <summary>When the next reminder is due (null when nothing is waiting).</summary>
    public static DateTimeOffset? NextWake(IEnumerable<ReminderModel> reminders)
    {
        DateTimeOffset? next = null;
        foreach (var reminder in reminders)
        {
            if (IsActive(reminder) && (next is null || reminder.DueAt < next))
            {
                next = reminder.DueAt;
            }
        }

        return next;
    }

    /// <summary>Shown in the widget: missed ones first, then the coming ones in time order.</summary>
    public static IReadOnlyList<ReminderModel> ForDisplay(IEnumerable<ReminderModel> reminders) =>
        reminders.Where(r => r.MissedAt is not null || IsActive(r))
            .OrderBy(r => r.MissedAt is null)
            .ThenBy(r => r.MissedAt ?? r.DueAt)
            .ToList();

    /// <summary>The user saw a missed reminder: forget the "missed" mark (and the reminder, if it was one-time).</summary>
    public static void Dismiss(IList<ReminderModel> reminders, string id)
    {
        if (reminders.FirstOrDefault(r => r.Id == id) is not { } reminder)
        {
            return;
        }

        reminder.MissedAt = null;
        if (reminder.Done)
        {
            reminders.Remove(reminder);
        }
    }

    /// <summary>Quick choices when adding a reminder: in 15 minutes, in an hour, this evening, tomorrow morning.</summary>
    public static DateTimeOffset QuickTime(string choice, DateTimeOffset now)
    {
        var local = now.ToLocalTime();
        DateTimeOffset At(DateTime day, int hour) =>
            new(day.Date.AddHours(hour), TimeZoneInfo.Local.GetUtcOffset(day.Date.AddHours(hour)));

        return choice switch
        {
            "15m" => Truncate(local.AddMinutes(15)),
            "1h" => Truncate(local.AddHours(1)),
            "evening" => local.Hour < 20 ? At(local.DateTime, 20) : At(local.DateTime.AddDays(1), 20),
            "tomorrow" => At(local.DateTime.AddDays(1), 9),
            _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, null),
        };
    }

    private static DateTimeOffset Truncate(DateTimeOffset value) =>
        new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, value.Offset);

    private static DateTime NextWeekday(DateTime local)
    {
        var next = local.AddDays(1);
        while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            next = next.AddDays(1);
        }

        return next;
    }
}
