using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SimpleFences.App.Infrastructure;
using SimpleFences.Core.Geometry;
using SimpleFences.Shell;

namespace SimpleFences.App.Views;

/// <summary>One tile of the Quick Actions panel. <paramref name="ToolTip"/> shows the shortcut when there is one.</summary>
public sealed record QuickActionItem(string Id, string Glyph, string Title, string? ToolTip, Action Run);

/// <summary>
/// Small panel of common actions, shown near the notification area (tray icon click or keyboard shortcut).
/// Closes on Escape, when it loses focus, or after an action (which runs once the panel is gone).
/// </summary>
public partial class QuickActionsWindow : Window
{
    private bool _closing;

    public QuickActionsWindow(IReadOnlyList<QuickActionItem> actions)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        Items.ItemsSource = actions;
        Deactivated += (_, _) => CloseOnce();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CloseOnce();
                e.Handled = true;
            }
        };
        SourceInitialized += (_, _) => SystemVisuals.RoundCorners(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) =>
        {
            if (!PlaceNearTray)
            {
                return; // off-screen rendering: stay where the caller put the window, take no focus
            }

            PlaceNearNotificationArea();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FirstButton()?.Focus());
        };
    }

    /// <summary>False only for off-screen rendering (documentation), so the window never moves onto the screen.</summary>
    public bool PlaceNearTray { get; init; } = true;

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: QuickActionItem item })
        {
            CloseOnce();
            Dispatcher.BeginInvoke(DispatcherPriority.Background, item.Run); // after the panel is gone (dialogs may open)
        }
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

    /// <summary>Bottom-right corner of the work area of the monitor under the cursor (where the tray usually is).</summary>
    private void PlaceNearNotificationArea()
    {
        var cursor = DesktopLayer.GetCursorPosition();
        var monitor = ScreenInfo.MonitorAt(new PixelPoint(cursor.X, cursor.Y));
        var area = ScreenInfo.ToPixelRect(monitor.WorkArea);
        double scale = ScreenInfo.Scale(monitor.Dpi);
        const double margin = 12;
        Left = (area.X + area.Width) / scale - ActualWidth - margin;
        Top = (area.Y + area.Height) / scale - ActualHeight - margin;
    }

    private Button? FirstButton()
    {
        if (Items.ItemContainerGenerator.ContainerFromIndex(0) is not DependencyObject container)
        {
            return null;
        }

        return FindButton(container);
    }

    private static Button? FindButton(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Button button)
            {
                return button;
            }

            if (FindButton(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
