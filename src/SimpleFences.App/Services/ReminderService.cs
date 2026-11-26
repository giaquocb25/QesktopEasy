using System.Windows.Threading;
using SimpleFences.App.Localization;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Widgets;

namespace SimpleFences.App.Services;

/// <summary>
/// Announces reminders. One timer set to the next due time (no polling loop); also checked at startup, after
/// sleep and when the clock changes. Reminders missed while the app was off are announced once, together.
/// </summary>
public sealed class ReminderService : IDisposable
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(1); // re-check at least hourly (clock drift)

    private readonly WidgetDataService _data;
    private readonly Action<string, string> _notify;
    private readonly DispatcherTimer _timer;
    private bool _checking;

    public ReminderService(WidgetDataService data, Dispatcher dispatcher, Action<string, string> notify)
    {
        _data = data;
        _notify = notify;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _timer.Tick += (_, _) => Check();
        _data.RemindersChanged += () =>
        {
            if (!_checking)
            {
                Schedule();
            }
        };
    }

    /// <summary>Handles what is due now (startup, wake-up, clock change, timer) and sets the timer again.</summary>
    public void Check()
    {
        _checking = true;
        try
        {
            var result = ReminderSchedule.Process(_data.Reminders.Reminders, DateTimeOffset.Now);
            if (result.Changed)
            {
                _data.RemindersEdited();
                Announce(result);
            }
        }
        finally
        {
            _checking = false;
        }

        Schedule();
    }

    public void Dispose() => _timer.Stop();

    private void Schedule()
    {
        _timer.Stop();
        if (ReminderSchedule.NextWake(_data.Reminders.Reminders) is not { } next)
        {
            return; // nothing waiting: no timer at all
        }

        var wait = next - DateTimeOffset.Now;
        _timer.Interval = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > MaxWait ? MaxWait : wait + TimeSpan.FromMilliseconds(250);
        _timer.Start();
    }

    /// <summary>A reminder that goes off before the appointment says when the appointment is.</summary>
    private static string WithTime(ReminderModel reminder) =>
        reminder.LeadMinutes <= 0 ? reminder.Text
            : reminder.Text + "\n" + Loc.F("Reminder_AtTime", reminder.EventAt.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture),
                Views.ReminderEditorWindow.LeadLabel(reminder.LeadMinutes));

    private void Announce(ReminderCheck result)
    {
        if (result.Fired.Count == 1)
        {
            _notify(Loc.T("Reminder_Title"), WithTime(result.Fired[0]));
        }
        else if (result.Fired.Count > 1)
        {
            _notify(Loc.F("Reminder_TitleMany", result.Fired.Count), string.Join("\n", result.Fired.Take(4).Select(r => "• " + WithTime(r))));
        }

        if (result.Missed.Count > 0)
        {
            string list = string.Join("\n", result.Missed.Take(4).Select(r => $"• {r.Text} ({r.MissedAt?.ToLocalTime():HH:mm dd/MM})"));
            _notify(Loc.F("Reminder_MissedTitle", result.Missed.Count), list);
        }

        Log.Info($"Reminders: {result.Fired.Count} announced, {result.Missed.Count} missed.");
    }
}
