using System.Windows;

namespace SimpleFences.App.Views;

/// <summary>Asks for a short text (e.g. a profile name).</summary>
public partial class TextInputDialog : Window
{
    public TextInputDialog(string title, string prompt, string initial, int maxLength)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        Title = title;
        Prompt.Text = prompt;
        Input.Text = initial;
        Input.MaxLength = maxLength;
        Loaded += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }

    public string Result => Input.Text.Trim();

    public static string? Ask(string title, string prompt, string initial, int maxLength, Window? owner = null)
    {
        var dialog = new TextInputDialog(title, prompt, initial, maxLength);
        return MessageDialog.ShowOwned(dialog, owner) == true && dialog.Result.Length > 0 ? dialog.Result : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = Result.Length > 0;
}
