using System.Windows;
using SimpleFences.App.Localization;

namespace SimpleFences.App.Views;

/// <summary>
/// Shown before uninstalling. Box items go back onto the Desktop unless unticked; hidden icons are always shown again;
/// Qesktop Easy's own data (settings, notes, reminders, layouts) is kept unless the user ticks the box.
/// </summary>
public partial class UninstallWindow : Window
{
    /// <param name="dataFolder">The data folder, or null when there is none.</param>
    public UninstallWindow(string? dataFolder)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        if (dataFolder is null)
        {
            DataPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            DataText.Text = Loc.F("Setup_DeleteDataDesc", dataFolder);
        }
    }

    public bool MoveItemsBack { get; private set; } = true;

    public bool DeleteData { get; private set; }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        MoveItemsBack = MoveBackBox.IsChecked == true;
        DeleteData = DeleteDataBox.IsChecked == true;
        DialogResult = true;
    }
}
