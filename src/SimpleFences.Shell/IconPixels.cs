using System.Runtime.InteropServices;
using SimpleFences.Shell.Interop;

namespace SimpleFences.Shell;

/// <summary>Premultiplied BGRA pixels, top-down rows, stride = Width * 4.</summary>
public sealed class IconPixels
{
    public IconPixels(int width, int height, byte[] bgra)
    {
        if (bgra.Length != width * height * 4)
        {
            throw new ArgumentException("Pixel buffer does not match the dimensions.", nameof(bgra));
        }

        Width = width;
        Height = height;
        Bgra = bgra;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Bgra { get; }

    public bool HasVisiblePixels()
    {
        for (int i = 3; i < Bgra.Length; i += 4)
        {
            if (Bgra[i] != 0)
            {
                return true;
            }
        }

        return false;
    }
}

internal static class GdiImaging
{
    private const int MaxDimension = 4096;

    public static IconPixels? FromHBitmap(IntPtr hbmp)
    {
        var raw = ReadRaw(hbmp, out bool sourceHasAlpha);
        if (raw is null)
        {
            return null;
        }

        NormalizeAlpha(raw.Bgra, sourceHasAlpha);
        return raw;
    }

    public static IconPixels? FromHIcon(IntPtr hicon)
    {
        if (!NativeMethods.GetIconInfo(hicon, out var info))
        {
            return null;
        }

        try
        {
            if (info.hbmColor == IntPtr.Zero)
            {
                return null; // Monochrome icons are not worth supporting.
            }

            var color = ReadRaw(info.hbmColor, out bool hasAlphaChannel);
            if (color is null)
            {
                return null;
            }

            bool anyAlpha = hasAlphaChannel && AnyAlpha(color.Bgra);
            if (!anyAlpha && info.hbmMask != IntPtr.Zero)
            {
                var mask = ReadRaw(info.hbmMask, out _);
                if (mask is not null && mask.Width == color.Width && mask.Height == color.Height)
                {
                    // Mask: black = opaque, white = transparent.
                    for (int i = 0; i < color.Bgra.Length; i += 4)
                    {
                        bool transparent = mask.Bgra[i] != 0;
                        if (transparent)
                        {
                            color.Bgra[i] = color.Bgra[i + 1] = color.Bgra[i + 2] = color.Bgra[i + 3] = 0;
                        }
                        else
                        {
                            color.Bgra[i + 3] = 255;
                        }
                    }

                    return color;
                }
            }

            NormalizeAlpha(color.Bgra, hasAlphaChannel);
            return color;
        }
        finally
        {
            if (info.hbmColor != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(info.hbmColor);
            }

            if (info.hbmMask != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(info.hbmMask);
            }
        }
    }

    /// <summary>
    /// Ensures the buffer is premultiplied BGRA. Shell bitmaps are usually premultiplied, but some
    /// providers return straight alpha or no alpha at all, so the format is detected per image.
    /// </summary>
    internal static void NormalizeAlpha(byte[] p, bool sourceHasAlpha)
    {
        if (!sourceHasAlpha || !AnyAlpha(p))
        {
            for (int i = 3; i < p.Length; i += 4)
            {
                p[i] = 255;
            }

            return;
        }

        bool straight = false;
        for (int i = 0; i < p.Length; i += 4)
        {
            byte a = p[i + 3];
            if (p[i] > a || p[i + 1] > a || p[i + 2] > a)
            {
                straight = true;
                break;
            }
        }

        if (!straight)
        {
            return;
        }

        for (int i = 0; i < p.Length; i += 4)
        {
            int a = p[i + 3];
            if (a == 255)
            {
                continue;
            }

            p[i] = (byte)(p[i] * a / 255);
            p[i + 1] = (byte)(p[i + 1] * a / 255);
            p[i + 2] = (byte)(p[i + 2] * a / 255);
        }
    }

    private static bool AnyAlpha(byte[] p)
    {
        for (int i = 3; i < p.Length; i += 4)
        {
            if (p[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static IconPixels? ReadRaw(IntPtr hbmp, out bool sourceHasAlpha)
    {
        sourceHasAlpha = false;
        if (NativeMethods.GetObject(hbmp, Marshal.SizeOf<BITMAP>(), out var bm) == 0)
        {
            return null;
        }

        int w = bm.bmWidth;
        int h = Math.Abs(bm.bmHeight);
        if (w <= 0 || h <= 0 || w > MaxDimension || h > MaxDimension)
        {
            return null;
        }

        sourceHasAlpha = bm.bmBitsPixel == 32;
        var pixels = new byte[w * h * 4];

        // BITMAPINFOHEADER followed by room for a colour table (unused for 32bpp BI_RGB).
        IntPtr bmi = Marshal.AllocHGlobal(Marshal.SizeOf<BITMAPINFOHEADER>() + 256 * 4);
        try
        {
            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            };
            Marshal.StructureToPtr(header, bmi, false);

            IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
            try
            {
                if (NativeMethods.GetDIBits(hdc, hbmp, 0, (uint)h, pixels, bmi, 0) == 0)
                {
                    return null;
                }
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(bmi);
        }

        return new IconPixels(w, h, pixels);
    }
}
