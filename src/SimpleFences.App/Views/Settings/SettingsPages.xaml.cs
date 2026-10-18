using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleFences.App.ViewModels;
using SimpleFences.Core.Models;

namespace SimpleFences.App.Views.Settings;

public partial class AppearancePage : UserControl
{
    public AppearancePage()
    {
        InitializeComponent();
    }
}

public partial class BoxesPage : UserControl
{
    public BoxesPage()
    {
        InitializeComponent();
    }
}

public partial class WidgetsPage : UserControl
{
    public WidgetsPage()
    {
        InitializeComponent();
    }
}

public partial class StartupPage : UserControl
{
    public StartupPage()
    {
        InitializeComponent();
    }
}

public partial class BackupPage : UserControl
{
    public BackupPage()
    {
        InitializeComponent();
    }
}

public partial class PerformancePage : UserControl
{
    public PerformancePage()
    {
        InitializeComponent();
    }
}

public partial class IntegrationPage : UserControl
{
    public IntegrationPage()
    {
        InitializeComponent();
    }
}

public partial class DiagnosticsPage : UserControl
{
    public DiagnosticsPage()
    {
        InitializeComponent();
    }
}

public partial class DataPage : UserControl
{
    public DataPage()
    {
        InitializeComponent();
    }
}

public partial class CapturePage : UserControl
{
    public CapturePage()
    {
        InitializeComponent();
    }
}

public partial class ExperimentalPage : UserControl
{
    public ExperimentalPage()
    {
        InitializeComponent();
    }
}

public partial class ShortcutsPage : UserControl
{
    public ShortcutsPage()
    {
        InitializeComponent();
    }

    private SettingsViewModel? ViewModel => DataContext as SettingsViewModel;

    // Recorder: while a box has focus every global shortcut is released, so the current one can be pressed again.
    private void Recorder_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ViewModel?.SuspendShortcuts(true);

    private void Recorder_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ViewModel?.SuspendShortcuts(false);

    private void Recorder_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || sender is not FrameworkElement { DataContext: ShortcutRowViewModel row })
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Back or Key.Delete)
        {
            vm.SetShortcut(row.Action, new HotkeySetting { Control = false, Alt = false, Shift = false, Windows = false, Key = string.Empty });
            return;
        }

        if (key is Key.Escape or Key.Tab)
        {
            Keyboard.ClearFocus();
            return;
        }

        string? name = key switch
        {
            >= Key.A and <= Key.Z => key.ToString(),
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.F1 and <= Key.F12 => key.ToString(),
            Key.Space => "Space",
            _ => null,
        };

        var modifiers = Keyboard.Modifiers;
        if (name is null || modifiers == ModifierKeys.None)
        {
            return; // wait for a complete combination
        }

        vm.SetShortcut(row.Action, new HotkeySetting
        {
            Control = modifiers.HasFlag(ModifierKeys.Control),
            Alt = modifiers.HasFlag(ModifierKeys.Alt),
            Shift = modifiers.HasFlag(ModifierKeys.Shift),
            Windows = modifiers.HasFlag(ModifierKeys.Windows),
            Key = name,
        });
    }
}
