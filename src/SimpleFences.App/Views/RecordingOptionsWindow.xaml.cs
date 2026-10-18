using System.Windows;
using SimpleFences.App.Localization;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Capture;
using SimpleFences.Shell;

namespace SimpleFences.App.Views;

/// <summary>Asked before every recording: which monitor, how long (30 s – 3 min) and whether to show the mouse pointer.</summary>
public partial class RecordingOptionsWindow : Window
{
    public RecordingOptionsWindow(IReadOnlyList<MonitorInfo> monitors, int monitorIndex, int limitSeconds, bool cursor, string folder)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        MonitorBox.ItemsSource = monitors.Select((m, i) => new Option<int>(i, MonitorLabel(m, i))).ToList();
        MonitorBox.SelectedValue = Math.Clamp(monitorIndex, 0, monitors.Count - 1);
        MonitorBox.IsEnabled = monitors.Count > 1;
        LimitBox.ItemsSource = CaptureMath.RecordingLimits.Select(s => new Option<int>(s, LimitLabel(s))).ToList();
        LimitBox.SelectedValue = CaptureMath.NormalizeLimit(limitSeconds);
        CursorBox.IsChecked = cursor;
        FolderText.Text = Loc.F("Record_SavedIn", folder);
    }

    public int ResultMonitor { get; private set; }

    public int ResultLimitSeconds { get; private set; }

    public bool ResultCursor { get; private set; }

    public static string MonitorLabel(MonitorInfo monitor, int index)
    {
        int width = monitor.Bounds.Right - monitor.Bounds.Left, height = monitor.Bounds.Bottom - monitor.Bounds.Top;
        return Loc.F(monitor.IsPrimary ? "Record_MonitorPrimary" : "Record_MonitorOther", index + 1, width, height);
    }

    public static string LimitLabel(int seconds) =>
        seconds < 60 ? Loc.F("Record_LimitSeconds", seconds) : Loc.F("Record_LimitMinutes", seconds / 60);

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        ResultMonitor = MonitorBox.SelectedValue is int m ? m : 0;
        ResultLimitSeconds = LimitBox.SelectedValue is int s ? s : CaptureMath.DefaultLimitSeconds;
        ResultCursor = CursorBox.IsChecked == true;
        DialogResult = true;
    }
}
