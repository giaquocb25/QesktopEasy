using System.Windows.Threading;
using SimpleFences.App.Localization;
using SimpleFences.Core.Calendar;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Models;

namespace SimpleFences.App.Services;

/// <summary>
/// Announces major holidays and the user's marked days once on the day (from 07:00, or at the first start after that),
/// and tells the calendars when the date changes. One timer set to the next 07:00 or midnight: no polling.
/// </summary>
public sealed class CalendarService : IDisposable
{
    private static readonly TimeSpan AnnounceFrom = TimeSpan.FromHours(7);

    private readonly WidgetDataService _data;
    private readonly Func<GlobalSettings> _settings;
    private readonly Action<string, string> _notify;
    private readonly DispatcherTimer _timer;
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Today);

    public CalendarService(WidgetDataService data, Dispatcher dispatcher, Func<GlobalSettings> settings, Action<string, string> notify)
    {
        _data = data;
        _settings = settings;
        _notify = notify;
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _timer.Tick += (_, _) => Check();
    }

    /// <summary>A new day started (midnight, or the PC woke up on another day).</summary>
    public event Action? DayChanged;

    /// <summary>Startup, timer, wake-up, clock change, setting changed.</summary>
    public void Check()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        if (today != _today)
        {
            _today = today;
            DayChanged?.Invoke();
        }

        var settings = _settings();
        string key = DayMark.Key(today);
        if (settings.CalendarAnnouncements && now.TimeOfDay >= AnnounceFrom && _data.Calendar.LastAnnounced != key)
        {
            var info = CalendarDayInfo.For(today, settings.CalendarFaith, _data.Calendar);
            var lines = info.Announcements(Loc.Culture.TwoLetterISOLanguageName == "vi");
            _data.Calendar.LastAnnounced = key;
            _data.CalendarEdited(notify: false);
            if (lines.Count > 0)
            {
                _notify(Loc.T("Calendar_AnnounceTitle"), string.Join("\n", lines.Take(4).Select(l => "• " + l)));
                Log.Info($"Calendar: announced {lines.Count} item(s) for today.");
            }
        }

        Schedule(now);
    }

    public void Dispose() => _timer.Stop();

    private void Schedule(DateTime now)
    {
        var at7 = now.Date + AnnounceFrom;
        var next = now < at7 ? at7 : now.Date.AddDays(1);
        _timer.Stop();
        _timer.Interval = next - now + TimeSpan.FromSeconds(2);
        _timer.Start();
    }
}
