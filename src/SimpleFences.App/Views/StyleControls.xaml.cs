using System.Windows;
using System.Windows.Controls;

namespace SimpleFences.App.Views;

/// <summary>Style editing controls bound to a StyleViewModel; reused by Settings and the per-box editor.</summary>
public partial class StyleControls : UserControl
{
    public static readonly DependencyProperty ShowAppearanceProperty =
        DependencyProperty.Register(nameof(ShowAppearance), typeof(bool), typeof(StyleControls), new PropertyMetadata(true));

    public static readonly DependencyProperty ShowIconLayoutProperty =
        DependencyProperty.Register(nameof(ShowIconLayout), typeof(bool), typeof(StyleControls), new PropertyMetadata(true));

    public StyleControls()
    {
        InitializeComponent();
    }

    public bool ShowAppearance
    {
        get => (bool)GetValue(ShowAppearanceProperty);
        set => SetValue(ShowAppearanceProperty, value);
    }

    public bool ShowIconLayout
    {
        get => (bool)GetValue(ShowIconLayoutProperty);
        set => SetValue(ShowIconLayoutProperty, value);
    }
}
