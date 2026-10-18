using System.Windows;
using SimpleFences.App.Localization;
using SimpleFences.Core.Updates;

namespace SimpleFences.App.Views;

/// <summary>
/// "A new version is available": release notes, then Update now (installed copy) or Open the download page (portable
/// copy), Skip this version, or Later. Nothing is downloaded before the user clicks.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly bool _canInstall;
    private CancellationTokenSource? _download;

    public UpdateWindow(ReleaseInfo release, Version current, bool canInstall)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        _canInstall = canInstall;
        Heading.Text = Loc.F("Update_Heading", UpdateCheck.Format(release.Version));
        SubText.Text = Loc.F(canInstall ? "Update_SubInstall" : "Update_SubPortable", UpdateCheck.Format(current));
        NotesBox.Text = release.Notes.Length > 0 ? release.Notes : Loc.T("Update_NoNotes");
        MainButton.Content = Loc.T(canInstall ? "Update_Install" : "Update_OpenPage");
        Closing += (_, _) => _download?.Cancel();
    }

    /// <summary>Downloads, verifies and starts the installer; returns an error message or null on success.</summary>
    public Func<IProgress<double>, CancellationToken, Task<string?>>? InstallRequested { get; set; }

    public event Action? SkipRequested;

    public event Action? OpenPageRequested;

    private async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (!_canInstall || InstallRequested is not { } install)
        {
            OpenPageRequested?.Invoke();
            Close();
            return;
        }

        MainButton.IsEnabled = false;
        SkipButton.IsEnabled = false;
        LaterButton.Content = Loc.T("Common_Cancel");
        ErrorText.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressText.Text = Loc.T("Update_Downloading");
        _download = new CancellationTokenSource();
        var progress = new Progress<double>(p =>
        {
            Progress.Value = p;
            ProgressText.Text = Loc.F("Update_DownloadingPercent", (int)(p * 100));
        });
        string? error = await install(progress, _download.Token);
        _download.Dispose();
        _download = null;
        if (error is null)
        {
            ProgressText.Text = Loc.T("Update_Installing"); // the installer closes this app and starts the new version
            LaterButton.IsEnabled = false;
            return;
        }

        ProgressPanel.Visibility = Visibility.Collapsed;
        ErrorText.Text = error;
        ErrorText.Visibility = Visibility.Visible;
        MainButton.IsEnabled = true;
        SkipButton.IsEnabled = true;
        LaterButton.Content = Loc.T("Update_Later");
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        SkipRequested?.Invoke();
        Close();
    }

    private void Later_Click(object sender, RoutedEventArgs e)
    {
        if (_download is { } download)
        {
            download.Cancel(); // the message "cancelled" appears; the window stays
            return;
        }

        Close();
    }
}
