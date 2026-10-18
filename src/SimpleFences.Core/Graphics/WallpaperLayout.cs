using SimpleFences.Core.Geometry;

namespace SimpleFences.Core.Graphics;

/// <summary>Same values as the Windows DESKTOP_WALLPAPER_POSITION enumeration.</summary>
public enum WallpaperPosition
{
    Center = 0,
    Tile = 1,
    Stretch = 2,
    Fit = 3,
    Fill = 4,
    Span = 5,
}

/// <summary>Where the wallpaper image is drawn (screen pixels). It may overflow the monitor; callers clip.</summary>
public readonly record struct WallpaperPlacement(double X, double Y, double Width, double Height, bool Tiled);

/// <summary>Reproduces how Windows lays a wallpaper out, so the frosted backdrop matches what is behind a box.</summary>
public static class WallpaperLayout
{
    public static WallpaperPlacement Place(double imageWidth, double imageHeight, PixelRect monitor, WallpaperPosition position, PixelRect virtualScreen)
    {
        if (imageWidth <= 0 || imageHeight <= 0)
        {
            return new WallpaperPlacement(monitor.X, monitor.Y, monitor.Width, monitor.Height, false);
        }

        var area = position == WallpaperPosition.Span ? virtualScreen : monitor;
        switch (position)
        {
            case WallpaperPosition.Center:
                return Centered(area, imageWidth, imageHeight);
            case WallpaperPosition.Tile:
                return new WallpaperPlacement(area.X, area.Y, imageWidth, imageHeight, true);
            case WallpaperPosition.Stretch:
                return new WallpaperPlacement(area.X, area.Y, area.Width, area.Height, false);
            case WallpaperPosition.Fit:
                double fit = Math.Min(area.Width / imageWidth, area.Height / imageHeight);
                return Centered(area, imageWidth * fit, imageHeight * fit);
            default: // Fill and Span
                double fill = Math.Max(area.Width / imageWidth, area.Height / imageHeight);
                return Centered(area, imageWidth * fill, imageHeight * fill);
        }
    }

    private static WallpaperPlacement Centered(PixelRect area, double width, double height) =>
        new(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height, false);
}
