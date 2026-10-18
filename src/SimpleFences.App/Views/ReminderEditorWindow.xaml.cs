using System.Windows;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Widgets;

namespace SimpleFences.App.Views;

/// <summary>A reminder at a chosen date and time, optionally repeating.</summary>
public partial class ReminderEditorWindow : Window
{
    public ReminderEditorWindow(string text)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        ReminderText.Text = text;
        var start = DateTime.Now.AddHours(1);
        DateBox.SelectedDate = start.Date;
        HourBox.ItemsSource = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList();
        MinuteBox.ItemsSource = Enumerable.Range(0, 12).Select(m => (m * 5).ToString("00")).ToList();
        HourBox.SelectedIndex = start.Hour;
        MinuteBox.SelectedIndex = 0;
        RepeatBox.ItemsSource = Enum.GetValues<ReminderRepeat>().Select(r => new Option<ReminderRepeat>(r, Loc.T("RepeatChoice_" + r))).ToList();
        RepeatBox.SelectedValue = ReminderRepeat.None;
        Loaded += (_, _) => ReminderText.Focus();
    }

    public string ResultText { get; private set; } = string.Empty;

    public DateTimeOffset ResultTime { get; private set; }

    public ReminderRepeat ResultRepeat { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string text = ReminderText.Text.Trim();
        if (text.Length == 0 || DateBox.SelectedDate is not { } date)
        {
            ShowError(Loc.T("Reminder_EditorMissing"));
            return;
        }

        var local = date.Date.AddHours(HourBox.SelectedIndex).AddMinutes(MinuteBox.SelectedIndex * 5);
        var due = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
        var repeat = RepeatBox.SelectedValue is ReminderRepeat r ? r : ReminderRepeat.None;
        if (due <= DateTimeOffset.Now && repeat == ReminderRepeat.None)
        {
            ShowError(Loc.T("Reminder_EditorPast"));
            return;
        }

        ResultText = text;
        ResultTime = ReminderSchedule.NextAfter(due, repeat, DateTimeOffset.Now);
        ResultRepeat = repeat;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
