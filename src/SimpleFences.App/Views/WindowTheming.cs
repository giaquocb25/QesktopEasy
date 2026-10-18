using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleFences.App.Infrastructure;
using SimpleFences.Shell;

namespace SimpleFences.App.Views;

/// <summary>
/// Gives normal windows (Settings, dialogs) the Windows 11 look: built-in WPF Fluent theme for standard
/// controls, the app's card/toggle styles, light/dark following Windows, and the user's accent colour.
/// </summary>
public static class WindowTheming
{
    private static readonly string Assembly = typeof(WindowTheming).Assembly.GetName().Name!;
    private static readonly Uri LightUri = new($"pack://application:,,,/{Assembly};component/Themes/SettingsColorsLight.xaml");
    private static readonly Uri DarkUri = new($"pack://application:,,,/{Assembly};component/Themes/SettingsColorsDark.xaml");
    private static readonly Uri IconUri = new($"pack://application:,,,/{Assembly};component/Assets/app.ico");

    public static void Apply(Window window)
    {
        bool light = ThemeInfo.SystemUsesLightTheme();
        try
        {
            window.ThemeMode = light ? ThemeMode.Light : ThemeMode.Dark;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // The Fluent theme is optional; SimpleFences styles still work without it.
            Core.Diagnostics.Log.Warn("Fluent theme unavailable.", ex);
        }

        // Styles live in App.xaml; only the light/dark colours are per window.
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = light ? LightUri : DarkUri });

        var accent = ThemeInfo.AccentColor();
        var shown = light ? accent : Mix(accent, Colors.White, 0.45);
        window.Resources["SF.Accent"] = ThemeInfo.Brush(shown);
        window.Resources["SF.AccentHover"] = ThemeInfo.Brush(Mix(shown, light ? Colors.White : Colors.Black, 0.1));
        window.Resources["SF.OnAccent"] = ThemeInfo.Brush(Luminance(shown) > 0.55 ? Colors.Black : Colors.White);

        window.SetResourceReference(Window.BackgroundProperty, "SF.WindowBackground");
        window.SetResourceReference(Window.ForegroundProperty, "SF.TextPrimary");
        window.FontFamily = (FontFamily)Application.Current.FindResource("SF.TextFont");
        window.UseLayoutRounding = true;
        try
        {
            window.Icon = BitmapFrame.Create(IconUri);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException)
        {
            Core.Diagnostics.Log.Warn("Window icon could not be loaded.", ex);
        }
    }

    /// <summary>For off-screen rendering (documentation/tests): show without activating anything.</summary>
    public static void MakeNonActivating(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        DesktopLayer.SetNoActivate(handle, true);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
}
