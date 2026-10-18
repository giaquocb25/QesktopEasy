using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleFences.App.Localization;
using SimpleFences.Core.Weather;
using SimpleFences.Core.Widgets;

namespace SimpleFences.App.Views;

/// <summary>Chooses the place of a weather widget from the built-in list (searched on this PC) or by coordinates.</summary>
public partial class PlacePickerWindow : Window
{
    public PlacePickerWindow(WeatherPlace? current)
    {
        WindowTheming.Apply(this);
        InitializeComponent();
        Results.ItemsSource = WeatherPlaces.Search(null, 200);
        if (current is not null)
        {
            Results.SelectedItem = WeatherPlaces.Search(current.Name.Split(',')[0], 1).FirstOrDefault(p => p.Name == current.Name);
            LatitudeBox.Text = current.Latitude.ToString("0.##", CultureInfo.CurrentCulture);
            LongitudeBox.Text = current.Longitude.ToString("0.##", CultureInfo.CurrentCulture);
        }

        Loaded += (_, _) => SearchBox.Focus();
    }

    public WeatherPlace? Result { get; private set; }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        Results.ItemsSource = WeatherPlaces.Search(SearchBox.Text, 200);
        if (Results.Items.Count > 0)
        {
            Results.SelectedIndex = 0;
        }
    }

    private void Results_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Results.SelectedItem is WeatherPlace)
        {
            Ok_Click(sender, e);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        // Coordinates typed by the user take precedence over the list.
        if (TryParse(LatitudeBox.Text, out double lat) && TryParse(LongitudeBox.Text, out double lon) && !MatchesSelection(lat, lon))
        {
            string name = string.IsNullOrWhiteSpace(CustomNameBox.Text)
                ? string.Format(CultureInfo.CurrentCulture, "{0:0.##}, {1:0.##}", lat, lon)
                : CustomNameBox.Text.Trim();
            var place = new WeatherPlace(name.Length > 80 ? name[..80] : name, lat, lon);
            if (!place.IsValid())
            {
                MessageDialog.Info(Loc.T("Place_Title"), Loc.T("Place_Invalid"), this);
                return;
            }

            Result = place;
        }
        else if (Results.SelectedItem is WeatherPlace selected)
        {
            Result = selected;
        }
        else
        {
            return;
        }

        DialogResult = true;
    }

    private bool MatchesSelection(double lat, double lon) =>
        Results.SelectedItem is WeatherPlace p && Math.Abs(p.Latitude - lat) < 0.006 && Math.Abs(p.Longitude - lon) < 0.006;

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
