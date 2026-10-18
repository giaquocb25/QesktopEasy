using System.Windows;
using SimpleFences.App.Localization;

namespace SimpleFences.App.Views;

/// <summary>Simple confirmation / information dialog in the app's style.</summary>
public partial class MessageDialog : Window
{
    public MessageDialog(string title, string message, string primaryText, string? secondaryText, bool danger)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        PrimaryButton.Content = primaryText;
        if (danger)
        {
            PrimaryButton.Style = (Style)FindResource("SF.DangerButton");
        }

        if (secondaryText is null)
        {
            SecondaryButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            SecondaryButton.Content = secondaryText;
        }
    }

    public static bool Confirm(string title, string message, string confirmText, bool danger = false, Window? owner = null)
    {
        var dialog = new MessageDialog(title, message, confirmText, Loc.T("Common_Cancel"), danger);
        return ShowOwned(dialog, owner) == true;
    }

    /// <summary>Two named answers; true = primary, false = secondary, null = closed.</summary>
    public static bool? Ask(string title, string message, string primaryText, string secondaryText, Window? owner = null) =>
        ShowOwned(new MessageDialog(title, message, primaryText, secondaryText, false), owner);

    public static void Info(string title, string message, Window? owner = null)
    {
        var dialog = new MessageDialog(title, message, Loc.T("Common_Ok"), null, false);
        ShowOwned(dialog, owner);
    }

    internal static bool? ShowOwned(Window dialog, Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        return dialog.ShowDialog();
    }

    private void Primary_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Secondary_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
