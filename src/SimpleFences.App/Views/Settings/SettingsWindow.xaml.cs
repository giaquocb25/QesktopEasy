using System.Windows;
using System.Windows.Media.Imaging;
using SimpleFences.App.ViewModels;

namespace SimpleFences.App.Views.Settings;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsViewModel viewModel)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        DataContext = viewModel;
        ViewModel = viewModel;
        AppIcon.Source = Icon as BitmapSource;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.SelectedPage))
            {
                Scroller.ScrollToTop();
            }
        };
    }

    public SettingsViewModel ViewModel { get; }

    /// <summary>The page area (full height, beyond the scroll viewport); used for off-screen rendering.</summary>
    public FrameworkElement PageHost => PagesHost;
}
