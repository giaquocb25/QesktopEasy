using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinPdf = Windows.Data.Pdf;
using WinStreams = Windows.Storage.Streams;

namespace SimpleFences.App.Services.Conversion;

/// <summary>Small pictures of PDF pages and images for the page editor and the preview (rendered by Windows).</summary>
internal static class Thumbnails
{
    public static async Task<BitmapSource> RenderPageAsync(WinPdf.PdfPage page, int width)
    {
        using var stream = new WinStreams.InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new WinPdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(16, width) });
        stream.Seek(0);
        using var managed = stream.AsStreamForRead();
        var memory = new MemoryStream();
        await managed.CopyToAsync(memory);
        memory.Position = 0;
        return Decode(memory, 0);
    }

    /// <summary>An image file decoded at <paramref name="width"/> pixels wide, turned upright as the camera recorded it.</summary>
    public static BitmapSource LoadImage(string path, int width)
    {
        using var file = File.OpenRead(path);
        var memory = new MemoryStream();
        file.CopyTo(memory);
        memory.Position = 0;
        var image = Decode(memory, width);
        return ImageOrientation.Upright(image, ImageOrientation.Read(path));
    }

    private static BitmapSource Decode(Stream stream, int width)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (width > 0)
        {
            bitmap.DecodePixelWidth = width;
        }

        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}

/// <summary>
/// Phone photos are often stored sideways with an EXIF "orientation" tag; Windows Photos turns them upright, so the
/// converter must too (otherwise "images to PDF" puts them on their side).
/// </summary>
internal static class ImageOrientation
{
    /// <summary>EXIF orientation 1–8 (1 = as stored).</summary>
    public static int Read(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (decoder.Frames.Count > 0 && decoder.Frames[0].Metadata is BitmapMetadata metadata
                && metadata.ContainsQuery("System.Photo.Orientation") && metadata.GetQuery("System.Photo.Orientation") is ushort value)
            {
                return value is >= 1 and <= 8 ? value : 1;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or InvalidOperationException
            or System.Runtime.InteropServices.COMException or ArgumentException)
        {
        }

        return 1;
    }

    public static BitmapSource Upright(BitmapSource image, int orientation)
    {
        Transform? transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(270) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(90) } },
            8 => new RotateTransform(270),
            _ => null,
        };
        if (transform is null)
        {
            return image;
        }

        var turned = new TransformedBitmap(image, transform);
        turned.Freeze();
        return turned;
    }
}
