using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SimpleFences.App.Infrastructure;
using SimpleFences.Core.Automation;
using SimpleFences.Core.Geometry;
using SimpleFences.Shell;

namespace SimpleFences.App.Views;

public sealed partial class LauncherResult : ObservableObject
{
    public LauncherResult(LauncherEntry entry)
    {
        Entry = entry;
    }

    public LauncherEntry Entry { get; }

    public string Name => Path.GetExtension(Entry.Name).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(Entry.Name).Equals(".url", StringComparison.OrdinalIgnoreCase)
        ? Path.GetFileNameWithoutExtension(Entry.Name)
        : Entry.Name;

    public string Source => Entry.Source;

    [ObservableProperty]
    private ImageSource? _icon;
}

/// <summary>
/// Quick Launcher: type a few letters to open something from a box, the Desktop or the Start menu. Searched on
/// this PC; accents and case do not matter. Enter opens, Esc closes, clicking elsewhere closes.
/// </summary>
public partial class LauncherWindow : Window
{
    private readonly IReadOnlyList<LauncherEntry> _entries;
    private readonly IconCache _icons;
    private bool _closing;

    public LauncherWindow(IReadOnlyList<LauncherEntry> entries, IconCache icons)
    {
        _entries = entries;
        _icons = icons;
        WindowTheming.Apply(this);
        InitializeComponent();
        Deactivated += (_, _) => CloseOnce();
        SourceInitialized += (_, _) => SystemVisuals.RoundCorners(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) =>
        {
            if (!PlaceOnScreen)
            {
                return; // off-screen rendering
            }

            var cursor = DesktopLayer.GetCursorPosition();
            var monitor = ScreenInfo.MonitorAt(new PixelPoint(cursor.X, cursor.Y));
            var area = ScreenInfo.ToPixelRect(monitor.WorkArea);
            double scale = ScreenInfo.Scale(monitor.Dpi);
            Left = (area.X + area.Width / 2) / scale - ActualWidth / 2;
            Top = (area.Y + area.Height * 0.22) / scale;
            Query.Focus();
        };
    }

    /// <summary>Opens a path with its default program; set by the caller.</summary>
    public Action<string>? Open { get; init; }

    /// <summary>False only for off-screen rendering (documentation).</summary>
    public bool PlaceOnScreen { get; init; } = true;

    /// <summary>For rendering: shows the results for a query without typing.</summary>
    public void ShowQuery(string text) => Query.Text = text;

    private void Query_TextChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var matches = LauncherSearch.Rank(Query.Text, _entries).Select(m => new LauncherResult(m)).ToList();
        Results.ItemsSource = matches;
        Results.Visibility = matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = matches.Count == 0 && Query.Text.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (matches.Count > 0)
        {
            Results.SelectedIndex = 0;
        }

        _ = LoadIconsAsync(matches);
    }

    private async Task LoadIconsAsync(IReadOnlyList<LauncherResult> results)
    {
        int size = (int)Math.Round(28 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        foreach (var result in results)
        {
            try
            {
                var (image, _) = await _icons.GetAsync(result.Entry.Path, DateTime.MinValue, size, false);
                result.Icon = image;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // no icon: the name is enough
            }
        }
    }

    private void Query_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                CloseOnce();
                e.Handled = true;
                break;
            case Key.Down when Results.Items.Count > 0:
                Results.SelectedIndex = Math.Min(Results.Items.Count - 1, Results.SelectedIndex + 1);
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when Results.Items.Count > 0:
                Results.SelectedIndex = Math.Max(0, Results.SelectedIndex - 1);
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                OpenSelected();
                e.Handled = true;
                break;
        }
    }

    private void Results_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void OpenSelected()
    {
        if (Results.SelectedItem is not LauncherResult result)
        {
            return;
        }

        string path = result.Entry.Path;
        CloseOnce();
        Open?.Invoke(path);
    }

    private void CloseOnce()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        Close();
    }
}
