using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SimpleFences.Core.Diagnostics;
using SimpleFences.Core.Geometry;
using SimpleFences.Core.Graphics;
using SimpleFences.Shell;

namespace SimpleFences.App.Infrastructure;

/// <summary>
/// The "High" box surface: a blurred, down-scaled copy of what Windows shows as wallpaper on every monitor.
/// It is built once (again only when the wallpaper or the monitors change) and boxes just move a viewbox over
/// it, so nothing is blurred per frame and no GPU effect runs continuously. Works the same on Windows 10 and 11.
/// </summary>
public sealed class FrostedBackdrop
{
    private const int Downscale = 6;
    private const int BlurRadius = 5; // in down-scaled pixels: about 30 screen pixels
    private const int BlurPasses = 3; // three box blurs ≈ a Gaussian blur

    public BitmapSource? Image { get; private set; }

    /// <summary>Screen area (physical pixels) covered by <see cref="Image"/>.</summary>
    public PixelRect Area { get; private set; }

    public bool IsAvailable => Image is not null;

    /// <summary>Viewbox (in image pixels) showing what lies behind <paramref name="screenRect"/>.</summary>
    public Rect ViewboxFor(PixelRect screenRect) => new(
        (screenRect.X - Area.X) / (double)Downscale,
        (screenRect.Y - Area.Y) / (double)Downscale,
        Math.Max(1, screenRect.Width / (double)Downscale),
        Math.Max(1, screenRect.Height / (double)Downscale));

    /// <returns>True when a frosted image is available afterwards.</returns>
    public bool Rebuild(IReadOnlyList<MonitorWallpaper> wallpapers)
    {
        try
        {
            Image = Build(wallpapers, out var area);
            Area = area;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn("Frosted backdrop could not be built; boxes use plain transparency.", ex);
            Image = null;
        }

        return Image is not null;
    }

    /// <summary>Uses a given picture (covering <paramref name="area"/> at one pixel per screen pixel) as the backdrop.</summary>
    public void UseImage(BitmapSource image, PixelRect area)
    {
        var small = new TransformedBitmap(image, new ScaleTransform(1.0 / Downscale, 1.0 / Downscale));
        int width = small.PixelWidth, height = small.PixelHeight, stride = width * 4;
        var converted = new FormatConvertedBitmap(small, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);
        for (int pass = 0; pass < BlurPasses; pass++)
        {
            BoxBlur(pixels, width, height, BlurRadius);
        }

        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        result.Freeze();
        Image = result;
        Area = area;
    }

    private static BitmapSource? Build(IReadOnlyList<MonitorWallpaper> wallpapers, out PixelRect area)
    {
        area = default;
        var shown = wallpapers.Where(w => w.ImagePath is not null && w.Monitor.Width > 0 && w.Monitor.Height > 0).ToList();
        if (shown.Count == 0)
        {
            return null;
        }

        int left = wallpapers.Min(w => w.Monitor.X), top = wallpapers.Min(w => w.Monitor.Y);
        int right = wallpapers.Max(w => w.Monitor.X + w.Monitor.Width), bottom = wallpapers.Max(w => w.Monitor.Y + w.Monitor.Height);
        area = PixelRect.FromEdges(left, top, right, bottom);
        int width = Math.Max(1, (area.Width + Downscale - 1) / Downscale);
        int height = Math.Max(1, (area.Height + Downscale - 1) / Downscale);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
            var decoded = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
            foreach (var wallpaper in shown)
            {
                var size = ImageSize(wallpaper.ImagePath!);
                var place = WallpaperLayout.Place(size.Width, size.Height, wallpaper.Monitor, wallpaper.Position, area);
                if (!decoded.TryGetValue(wallpaper.ImagePath!, out var image))
                {
                    image = Decode(wallpaper.ImagePath!, (int)Math.Ceiling(place.Width / Downscale));
                    decoded[wallpaper.ImagePath!] = image;
                }

                var monitor = Scale(wallpaper.Monitor.X, wallpaper.Monitor.Y, wallpaper.Monitor.Width, wallpaper.Monitor.Height, area);
                var target = Scale(place.X, place.Y, place.Width, place.Height, area);
                dc.PushClip(new RectangleGeometry(monitor));
                if (place.Tiled)
                {
                    var brush = new ImageBrush(image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = target, Stretch = Stretch.Fill };
                    dc.DrawRectangle(brush, null, monitor);
                }
                else
                {
                    dc.DrawImage(image, target);
                }

                dc.Pop();
            }
        }

        var rendered = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        int stride = width * 4;
        var pixels = new byte[stride * height];
        rendered.CopyPixels(pixels, stride, 0);
        for (int pass = 0; pass < BlurPasses; pass++)
        {
            BoxBlur(pixels, width, height, BlurRadius);
        }

        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        result.Freeze();
        Log.Info($"Frosted backdrop built: {width}x{height} for {area.Width}x{area.Height} screen pixels, {shown.Count} monitor(s).");
        return result;
    }

    private static Rect Scale(double x, double y, double w, double h, PixelRect area) =>
        new((x - area.X) / Downscale, (y - area.Y) / Downscale, w / Downscale, h / Downscale);

    private static Size ImageSize(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        return new Size(frame.PixelWidth, frame.PixelHeight);
    }

    /// <summary>Decodes straight to the small size (never the full-resolution image) and releases the file.</summary>
    private static BitmapSource Decode(string path, int pixelWidth)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(path);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
        image.DecodePixelWidth = Math.Clamp(pixelWidth, 1, 4096);
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>Separable box blur on premultiplied BGRA pixels (edges clamp). Three passes approximate a Gaussian.</summary>
    internal static void BoxBlur(byte[] pixels, int width, int height, int radius)
    {
        var buffer = new byte[pixels.Length];
        Pass(pixels, buffer, width, height, radius, horizontal: true);
        Pass(buffer, pixels, width, height, radius, horizontal: false);
    }

    private static void Pass(byte[] source, byte[] target, int width, int height, int radius, bool horizontal)
    {
        int lines = horizontal ? height : width;
        int length = horizontal ? width : height;
        int window = radius * 2 + 1;
        Span<int> sum = stackalloc int[4];
        for (int line = 0; line < lines; line++)
        {
            sum.Clear();
            for (int k = -radius; k <= radius; k++)
            {
                int i = Index(line, Math.Clamp(k, 0, length - 1), width, horizontal);
                for (int c = 0; c < 4; c++)
                {
                    sum[c] += source[i + c];
                }
            }

            for (int pos = 0; pos < length; pos++)
            {
                int o = Index(line, pos, width, horizontal);
                for (int c = 0; c < 4; c++)
                {
                    target[o + c] = (byte)(sum[c] / window);
                }

                int add = Index(line, Math.Min(pos + radius + 1, length - 1), width, horizontal);
                int remove = Index(line, Math.Max(pos - radius, 0), width, horizontal);
                for (int c = 0; c < 4; c++)
                {
                    sum[c] += source[add + c] - source[remove + c];
                }
            }
        }
    }

    private static int Index(int line, int pos, int width, bool horizontal) =>
        (horizontal ? line * width + pos : pos * width + line) * 4;
}
