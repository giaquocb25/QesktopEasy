using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace SimpleFences.Capture;

/// <summary>A rectangle inside the captured monitor or window, in its pixels.</summary>
public readonly record struct CaptureRegion(int X, int Y, int Width, int Height);

/// <summary>Screenshots with Windows.Graphics.Capture (what the screen really shows, including hardware-accelerated apps).</summary>
public static class ScreenCapture
{
    /// <summary>Windows.Graphics.Capture is available (Windows 10 1903+ with a supported graphics driver).</summary>
    public static bool IsSupported()
    {
        try
        {
            return GraphicsCaptureSession.IsSupported();
        }
        catch (Exception ex) when (ex is TypeLoadException or System.Runtime.InteropServices.COMException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Captures one frame of a monitor and saves it (or the <paramref name="region"/> of it) as PNG or JPEG.</summary>
    public static Task SaveMonitorAsync(IntPtr hmonitor, string path, CaptureRegion? region = null, bool includeCursor = false, bool jpeg = false) =>
        SaveAsync(CaptureInterop.ForMonitor(hmonitor), path, region, includeCursor, jpeg);

    public static Task SaveWindowAsync(IntPtr hwnd, string path, CaptureRegion? region = null, bool jpeg = false) =>
        SaveAsync(CaptureInterop.ForWindow(hwnd), path, region, false, jpeg);

    private static async Task SaveAsync(GraphicsCaptureItem item, string path, CaptureRegion? region, bool includeCursor, bool jpeg)
    {
        using var frame = await GrabFrameAsync(item, includeCursor, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        using var memory = new InMemoryRandomAccessStream();
        BitmapEncoder encoder;
        SoftwareBitmap bitmap = frame;
        if (jpeg)
        {
            var quality = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.92f, Windows.Foundation.PropertyType.Single) };
            encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, memory, quality);
            bitmap = SoftwareBitmap.Convert(frame, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore); // JPEG has no alpha
        }
        else
        {
            encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, memory);
        }

        encoder.SetSoftwareBitmap(bitmap);
        if (region is { } r)
        {
            int x = Math.Clamp(r.X, 0, bitmap.PixelWidth - 1), y = Math.Clamp(r.Y, 0, bitmap.PixelHeight - 1);
            encoder.BitmapTransform.Bounds = new BitmapBounds
            {
                X = (uint)x,
                Y = (uint)y,
                Width = (uint)Math.Clamp(r.Width, 1, bitmap.PixelWidth - x),
                Height = (uint)Math.Clamp(r.Height, 1, bitmap.PixelHeight - y),
            };
        }

        await encoder.FlushAsync();
        if (!ReferenceEquals(bitmap, frame))
        {
            bitmap.Dispose();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        memory.Seek(0);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write); // never overwrites
        await memory.AsStreamForRead().CopyToAsync(file).ConfigureAwait(false);
    }

    internal static async Task<SoftwareBitmap> GrabFrameAsync(GraphicsCaptureItem item, bool includeCursor, TimeSpan timeout)
    {
        var device = CaptureInterop.CreateDevice();
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        Configure(session, includeCursor);
        var result = new TaskCompletionSource<SoftwareBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += async (sender, _) =>
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null || result.Task.IsCompleted)
            {
                return;
            }

            try
            {
                result.TrySetResult(await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Premultiplied));
            }
            catch (Exception ex)
            {
                result.TrySetException(ex);
            }
        };
        session.StartCapture();
        if (await Task.WhenAny(result.Task, Task.Delay(timeout)) != result.Task)
        {
            throw new TimeoutException("No frame was captured.");
        }

        return await result.Task;
    }

    /// <summary>No yellow capture border where Windows allows it (Windows 11); cursor only when asked.</summary>
    internal static void Configure(GraphicsCaptureSession session, bool includeCursor)
    {
        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
        {
            session.IsCursorCaptureEnabled = includeCursor;
        }

        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
        {
            try
            {
                session.IsBorderRequired = false;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                // Not allowed for this app: Windows keeps its border (it shows that the screen is being captured).
            }
        }
    }
}
