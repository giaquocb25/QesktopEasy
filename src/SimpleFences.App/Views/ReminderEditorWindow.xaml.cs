using System.Windows;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Widgets;

namespace SimpleFences.App.Views;

/// <summary>A reminder at a chosen date and time, optionally repeating, going off some minutes before the appointment.</summary>
public partial class ReminderEditorWindow : Window
{
    public ReminderEditorWindow(string text)
        : this(text, null, 0)
    {
    }

    /// <param name="day">Day picked on the calendar (the time starts at 08:00), or null for "in an hour".</param>
    /// <param name="defaultLead">Minutes before the appointment the reminder goes off (Settings → Widgets).</param>
    public ReminderEditorWindow(string text, DateTime? day, int defaultLead)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        ReminderText.Text = text;
        var start = day is { } d && d.Date != DateTime.Today ? d.Date.AddHours(8) : DateTime.Now.AddHours(1);
        DateBox.SelectedDate = start.Date;
        HourBox.ItemsSource = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList();
        MinuteBox.ItemsSource = Enumerable.Range(0, 12).Select(m => (m * 5).ToString("00")).ToList();
        HourBox.SelectedIndex = start.Hour;
        MinuteBox.SelectedIndex = 0;
        var leads = ReminderModel.LeadChoices.Contains(defaultLead) ? ReminderModel.LeadChoices : [.. ReminderModel.LeadChoices, defaultLead];
        LeadBox.ItemsSource = leads.Order().Select(m => new Option<int>(m, LeadLabel(m))).ToList();
        LeadBox.SelectedValue = defaultLead;
        RepeatBox.ItemsSource = Enum.GetValues<ReminderRepeat>().Select(r => new Option<ReminderRepeat>(r, Loc.T("RepeatChoice_" + r))).ToList();
        RepeatBox.SelectedValue = ReminderRepeat.None;
        Loaded += (_, _) => ReminderText.Focus();
    }

    public string ResultText { get; private set; } = string.Empty;

    /// <summary>When the reminder goes off (the appointment minus <see cref="ResultLead"/>).</summary>
    public DateTimeOffset ResultTime { get; private set; }

    public ReminderRepeat ResultRepeat { get; private set; }

    public int ResultLead { get; private set; }

    /// <summary>"At the time", "15 minutes before", "1 hour before", "1 day before".</summary>
    public static string LeadLabel(int minutes) => minutes switch
    {
        0 => Loc.T("Reminder_LeadNone"),
        < 60 => Loc.F("Reminder_LeadMinutes", minutes),
        _ when minutes % 1440 == 0 => Loc.F("Reminder_LeadDays", minutes / 1440),
        _ when minutes % 60 == 0 => Loc.F("Reminder_LeadHours", minutes / 60),
        _ => Loc.F("Reminder_LeadMinutes", minutes),
    };

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string text = ReminderText.Text.Trim();
        if (text.Length == 0 || DateBox.SelectedDate is not { } date)
        {
            ShowError(Loc.T("Reminder_EditorMissing"));
            return;
        }

        var local = date.Date.AddHours(HourBox.SelectedIndex).AddMinutes(MinuteBox.SelectedIndex * 5);
        var appointment = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
        var repeat = RepeatBox.SelectedValue is ReminderRepeat r ? r : ReminderRepeat.None;
        int lead = LeadBox.SelectedValue is int l ? l : 0;
        var now = DateTimeOffset.Now;
        if (appointment <= now && repeat == ReminderRepeat.None)
        {
            ShowError(Loc.T("Reminder_EditorPast"));
            return;
        }

        appointment = ReminderSchedule.NextAfter(appointment, repeat, now);
        var due = appointment.AddMinutes(-lead);
        if (due <= now)
        {
            // Less time left than the lead: remind right away, the appointment time stays the same.
            lead = Math.Max(0, (int)Math.Floor((appointment - now).TotalMinutes));
            due = appointment.AddMinutes(-lead);
        }

        ResultText = text;
        ResultTime = due;
        ResultRepeat = repeat;
        ResultLead = lead;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
