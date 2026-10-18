using System.Windows.Media;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Models;
using SimpleFences.Shell;
using SimpleFences.Shell.Interop;

namespace SimpleFences.App.Infrastructure;

/// <summary>Monitor geometry in physical pixels plus small DPI helpers.</summary>
public static class ScreenInfo
{
    public static IReadOnlyList<PixelRect> WorkAreas() =>
        DisplayMonitors.GetAll().Select(m => ToPixelRect(m.WorkArea)).ToList();

    public static MonitorInfo MonitorAt(PixelPoint point)
    {
        var monitors = DisplayMonitors.GetAll();
        return monitors.FirstOrDefault(m => ToPixelRect(m.Bounds).Contains(point))
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors[0];
    }

    public static MonitorInfo Primary() => DisplayMonitors.GetAll().First(m => m.IsPrimary);

    public static PixelRect ToPixelRect(RECT r) => PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom);

    public static double Scale(uint dpi) => dpi / 96.0;

    public static int ToPx(double dip, double scale) => (int)Math.Round(dip * scale);
}

/// <summary>Windows theme and accent colour.</summary>
public static class ThemeInfo
{
    public static ThemeKind Resolve(ThemePreference preference) => preference switch
    {
        ThemePreference.Light => ThemeKind.Light,
        ThemePreference.Dark => ThemeKind.Dark,
        _ => SystemInfo.AppsUseLightTheme() ? ThemeKind.Light : ThemeKind.Dark,
    };

    public static bool SystemUsesLightTheme() => SystemInfo.AppsUseLightTheme();

    public static Color AccentColor()
    {
        uint? argb = SystemInfo.GetAccentColor();
        if (argb is not { } v)
        {
            return Color.FromRgb(0x00, 0x78, 0xD4);
        }

        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public static Color ParseColor(string hex, double opacity = 1)
    {
        BoxStyle.TryParseColor(hex, out byte r, out byte g, out byte b);
        return Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), r, g, b);
    }

    public static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
