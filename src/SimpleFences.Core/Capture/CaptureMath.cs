using SimpleFences.Core.Geometry;

namespace SimpleFences.Core.Capture;

public enum ScreenshotFormat
{
    Png,
    Jpeg,
}

/// <summary>Pure rules of the screenshot and recording tool (testable without capturing anything).</summary>
public static class CaptureMath
{
    /// <summary>The recording lengths the user can choose: 30 seconds, 1, 2 or 3 minutes (3 minutes is the maximum).</summary>
    public static IReadOnlyList<int> RecordingLimits { get; } = [30, 60, 120, 180];

    public static IReadOnlyList<int> FrameRates { get; } = [15, 30];

    public const int DefaultLimitSeconds = 60;

    public static int NormalizeLimit(int seconds) => RecordingLimits.Contains(seconds) ? seconds : DefaultLimitSeconds;

    public static int NormalizeFrameRate(int fps) => FrameRates.Contains(fps) ? fps : 30;

    /// <summary>The monitor that holds most of <paramref name="selection"/>; -1 when it is on no monitor.</summary>
    public static int PickMonitor(PixelRect selection, IReadOnlyList<PixelRect> monitors)
    {
        int best = -1;
        long bestArea = 0;
        for (int i = 0; i < monitors.Count; i++)
        {
            var overlap = selection.Intersect(monitors[i]);
            long area = overlap.IsEmpty ? 0 : (long)overlap.Width * overlap.Height;
            if (area > bestArea)
            {
                best = i;
                bestArea = area;
            }
        }

        return best;
    }

    /// <summary>
    /// The part of <paramref name="selection"/> (screen pixels) inside <paramref name="monitor"/>, relative to the
    /// monitor's top-left corner, as the captured monitor picture is cropped. Null when nothing is left.
    /// </summary>
    public static PixelRect? RegionInMonitor(PixelRect selection, PixelRect monitor)
    {
        var inside = selection.Intersect(monitor);
        if (inside.IsEmpty)
        {
            return null;
        }

        return inside.Offset(-monitor.X, -monitor.Y);
    }

    /// <summary>"Ảnh chụp 2026-10-18 14.05.33.png" (time) or "Ảnh chụp 0007.png" (numbered). No characters Windows forbids.</summary>
    public static string FileName(string prefix, string extension, DateTime now, bool timestamp, int number) =>
        timestamp
            ? $"{prefix} {now:yyyy-MM-dd HH.mm.ss}{extension}"
            : $"{prefix} {number:0000}{extension}";

    /// <summary>
    /// A file name in <paramref name="folder"/> that does not exist yet (nothing is ever overwritten). Time names get
    /// " (2)", " (3)"… when two captures fall in the same second; numbered names take the next free number.
    /// </summary>
    public static string NextFreePath(string folder, string prefix, string extension, DateTime now, bool timestamp, Func<string, bool> exists)
    {
        if (timestamp)
        {
            string first = Path.Combine(folder, FileName(prefix, extension, now, true, 0));
            if (!exists(first))
            {
                return first;
            }

            for (int i = 2; i < 10_000; i++)
            {
                string candidate = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(first)} ({i}){extension}");
                if (!exists(candidate))
                {
                    return candidate;
                }
            }
        }
        else
        {
            for (int i = 1; i < 100_000; i++)
            {
                string candidate = Path.Combine(folder, FileName(prefix, extension, now, false, i));
                if (!exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return Path.Combine(folder, $"{prefix} {Guid.NewGuid():N}{extension}");
    }

    /// <summary>"0:07 / 1:00" for the recording indicator.</summary>
    public static string FormatProgress(TimeSpan elapsed, TimeSpan limit) => $"{Format(elapsed)} / {Format(limit)}";

    public static string Format(TimeSpan t)
    {
        if (t < TimeSpan.Zero)
        {
            t = TimeSpan.Zero;
        }

        return $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    /// <summary>The video encoder needs even sizes; a 1-pixel edge is dropped instead of scaling the picture.</summary>
    public static (int Width, int Height) EvenSize(int width, int height) => (Math.Max(2, width & ~1), Math.Max(2, height & ~1));
}
