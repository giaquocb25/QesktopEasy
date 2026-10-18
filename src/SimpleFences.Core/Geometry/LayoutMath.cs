namespace SimpleFences.Core.Geometry;

[Flags]
public enum ResizeEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
}

/// <summary>Snapping parameters, already converted to physical pixels.</summary>
public sealed record SnapOptions(bool SnapToGrid, int GridSize, bool SnapToEdges, int SnapDistance, int Gap)
{
    public static SnapOptions None { get; } = new(false, 1, false, 0, 0);
}

/// <summary>Pure layout rules for boxes (all values in physical pixels).</summary>
public static class LayoutMath
{
    /// <summary>
    /// Returns the rectangle unchanged when enough of its title strip is on some work area; otherwise
    /// moves (and if necessary shrinks) it into the nearest work area so it can be grabbed again.
    /// </summary>
    public static PixelRect EnsureVisible(PixelRect rect, IReadOnlyList<PixelRect> workAreas, int titleHeight, int minVisible)
    {
        if (workAreas.Count == 0)
        {
            return rect;
        }

        var title = rect with { Height = Math.Max(1, Math.Min(rect.Height, titleHeight)) };
        int needWidth = Math.Min(minVisible, rect.Width);
        int needHeight = Math.Max(1, title.Height / 2);
        foreach (var area in workAreas)
        {
            var overlap = title.Intersect(area);
            if (overlap.Width >= needWidth && overlap.Height >= needHeight)
            {
                return rect;
            }
        }

        var target = workAreas.MinBy(a => DistanceSquared(a, rect.Center));
        int w = Math.Min(rect.Width, target.Width);
        int h = Math.Min(rect.Height, target.Height);
        int x = Math.Clamp(rect.X, target.X, target.Right - w);
        int y = Math.Clamp(rect.Y, target.Y, target.Bottom - h);
        return new PixelRect(x, y, w, h);
    }

    /// <summary>New bounds when an edge/corner is dragged by (dx, dy); the opposite edges stay fixed.</summary>
    public static PixelRect Resize(PixelRect start, ResizeEdges edges, int dx, int dy, int minWidth, int minHeight)
    {
        int left = start.X, top = start.Y, right = start.Right, bottom = start.Bottom;
        if (edges.HasFlag(ResizeEdges.Left))
        {
            left = Math.Min(left + dx, right - minWidth);
        }

        if (edges.HasFlag(ResizeEdges.Right))
        {
            right = Math.Max(right + dx, left + minWidth);
        }

        if (edges.HasFlag(ResizeEdges.Top))
        {
            top = Math.Min(top + dy, bottom - minHeight);
        }

        if (edges.HasFlag(ResizeEdges.Bottom))
        {
            bottom = Math.Max(bottom + dy, top + minHeight);
        }

        return PixelRect.FromEdges(left, top, right, bottom);
    }

    /// <summary>Snaps a moved box to work-area edges and other boxes, otherwise to the grid. Size never changes.</summary>
    public static PixelRect SnapMove(PixelRect rect, SnapOptions options, IReadOnlyList<PixelRect> others, IReadOnlyList<PixelRect> workAreas)
    {
        int x = rect.X, y = rect.Y;
        bool snappedX = false, snappedY = false;

        if (options.SnapToEdges && options.SnapDistance > 0)
        {
            var xCandidates = new List<int>();
            var yCandidates = new List<int>();
            foreach (var area in workAreas)
            {
                xCandidates.Add(area.X + options.Gap);
                xCandidates.Add(area.Right - options.Gap - rect.Width);
                yCandidates.Add(area.Y + options.Gap);
                yCandidates.Add(area.Bottom - options.Gap - rect.Height);
            }

            foreach (var other in others)
            {
                xCandidates.Add(other.X);
                xCandidates.Add(other.Right - rect.Width);
                xCandidates.Add(other.Right + options.Gap);
                xCandidates.Add(other.X - options.Gap - rect.Width);
                yCandidates.Add(other.Y);
                yCandidates.Add(other.Bottom - rect.Height);
                yCandidates.Add(other.Bottom + options.Gap);
                yCandidates.Add(other.Y - options.Gap - rect.Height);
            }

            snappedX = TrySnap(rect.X, xCandidates, options.SnapDistance, out x);
            snappedY = TrySnap(rect.Y, yCandidates, options.SnapDistance, out y);
        }

        if (options.SnapToGrid && options.GridSize > 1)
        {
            if (!snappedX)
            {
                x = RoundTo(rect.X, options.GridSize);
            }

            if (!snappedY)
            {
                y = RoundTo(rect.Y, options.GridSize);
            }
        }

        return rect with { X = x, Y = y };
    }

    /// <summary>Snaps only the dragged edges of a resized box, then enforces the minimum size.</summary>
    public static PixelRect SnapResize(
        PixelRect rect, ResizeEdges edges, SnapOptions options, IReadOnlyList<PixelRect> others, IReadOnlyList<PixelRect> workAreas, int minWidth, int minHeight)
    {
        int left = rect.X, top = rect.Y, right = rect.Right, bottom = rect.Bottom;

        int SnapEdge(int value, IEnumerable<int> candidates)
        {
            if (options.SnapToEdges && options.SnapDistance > 0 && TrySnap(value, candidates.ToList(), options.SnapDistance, out int snapped))
            {
                return snapped;
            }

            return options.SnapToGrid && options.GridSize > 1 ? RoundTo(value, options.GridSize) : value;
        }

        if (edges.HasFlag(ResizeEdges.Left))
        {
            left = SnapEdge(left, workAreas.Select(a => a.X + options.Gap).Concat(others.SelectMany(o => new[] { o.X, o.Right + options.Gap })));
        }

        if (edges.HasFlag(ResizeEdges.Right))
        {
            right = SnapEdge(right, workAreas.Select(a => a.Right - options.Gap).Concat(others.SelectMany(o => new[] { o.Right, o.X - options.Gap })));
        }

        if (edges.HasFlag(ResizeEdges.Top))
        {
            top = SnapEdge(top, workAreas.Select(a => a.Y + options.Gap).Concat(others.SelectMany(o => new[] { o.Y, o.Bottom + options.Gap })));
        }

        if (edges.HasFlag(ResizeEdges.Bottom))
        {
            bottom = SnapEdge(bottom, workAreas.Select(a => a.Bottom - options.Gap).Concat(others.SelectMany(o => new[] { o.Bottom, o.Y - options.Gap })));
        }

        if (right - left < minWidth)
        {
            if (edges.HasFlag(ResizeEdges.Left))
            {
                left = right - minWidth;
            }
            else
            {
                right = left + minWidth;
            }
        }

        if (bottom - top < minHeight)
        {
            if (edges.HasFlag(ResizeEdges.Top))
            {
                top = bottom - minHeight;
            }
            else
            {
                bottom = top + minHeight;
            }
        }

        return PixelRect.FromEdges(left, top, right, bottom);
    }

    /// <summary>
    /// Places the first-run boxes side by side from the top-right corner (Windows lines up Desktop icons from the
    /// top-left, so they stay visible), wrapping to a new row below when the row is full.
    /// </summary>
    public static IReadOnlyList<PixelRect> StarterPositions(PixelRect workArea, int count, int width, int height, int margin, int gap)
    {
        width = Math.Min(width, Math.Max(1, workArea.Width - 2 * margin));
        height = Math.Min(height, Math.Max(1, workArea.Height - 2 * margin));
        int perRow = Math.Max(1, (workArea.Width - 2 * margin + gap) / (width + gap));
        var result = new List<PixelRect>(count);
        for (int i = 0; i < count; i++)
        {
            int column = i % perRow, row = i / perRow;
            int x = workArea.Right - margin - width - column * (width + gap);
            int y = Math.Min(workArea.Y + margin + row * (height + gap), workArea.Bottom - margin - height);
            result.Add(new PixelRect(x, y, width, height));
        }

        return result;
    }

    /// <summary>
    /// First place for a new widget that overlaps nothing: columns from the right edge, top to bottom.
    /// Falls back to a cascade when the screen is full.
    /// </summary>
    public static PixelRect FindFreeSpot(IReadOnlyList<PixelRect> existing, PixelRect workArea, int width, int height, int margin, int gap)
    {
        width = Math.Min(width, Math.Max(1, workArea.Width - 2 * margin));
        height = Math.Min(height, Math.Max(1, workArea.Height - 2 * margin));
        int stepY = Math.Max(8, height / 4);
        for (int x = workArea.Right - margin - width; x >= workArea.X + margin; x -= width + gap)
        {
            for (int y = workArea.Y + margin; y + height <= workArea.Bottom - margin; y += stepY)
            {
                var candidate = new PixelRect(x, y, width, height);
                var padded = new PixelRect(x - gap, y - gap, width + 2 * gap, height + 2 * gap);
                if (!existing.Any(e => e.X < padded.Right && padded.X < e.Right && e.Y < padded.Bottom && padded.Y < e.Bottom))
                {
                    return candidate;
                }
            }
        }

        return CascadePosition(existing, workArea, width, height, margin, Math.Max(16, gap * 2));
    }

    /// <summary>Position for a new box: cascades from the top-left of the work area, avoiding existing boxes' origins.</summary>
    public static PixelRect CascadePosition(IReadOnlyList<PixelRect> existing, PixelRect workArea, int width, int height, int margin, int step)
    {
        width = Math.Min(width, Math.Max(1, workArea.Width - 2 * margin));
        height = Math.Min(height, Math.Max(1, workArea.Height - 2 * margin));
        step = Math.Max(1, step);
        int maxX = workArea.Right - margin - width;
        int maxY = workArea.Bottom - margin - height;

        bool Taken(int x, int y) => existing.Any(e => Math.Abs(e.X - x) <= step / 2 && Math.Abs(e.Y - y) <= step / 2);

        // Diagonal cascades ("lanes"), each lane starting further right.
        for (int lane = 0; lane < 20; lane++)
        {
            int startX = workArea.X + margin + lane * step * 4;
            for (int k = 0; ; k++)
            {
                int x = startX + k * step, y = workArea.Y + margin + k * step;
                if (x > maxX || y > maxY)
                {
                    break;
                }

                if (!Taken(x, y))
                {
                    return new PixelRect(x, y, width, height);
                }
            }
        }

        return new PixelRect(workArea.X + margin, workArea.Y + margin, width, height);
    }

    /// <summary>Items whose centre lies inside the region (used to pick desktop icons under a drawn box).</summary>
    public static IReadOnlyList<T> ItemsInside<T>(PixelRect region, IEnumerable<T> items, Func<T, PixelRect> bounds) =>
        items.Where(i => region.Contains(bounds(i).Center)).ToList();

    public static int RoundTo(int value, int grid) => (int)Math.Round(value / (double)grid, MidpointRounding.AwayFromZero) * grid;

    private static bool TrySnap(int value, List<int> candidates, int distance, out int result)
    {
        result = value;
        int best = int.MaxValue;
        foreach (int candidate in candidates)
        {
            int d = Math.Abs(candidate - value);
            if (d <= distance && d < best)
            {
                best = d;
                result = candidate;
            }
        }

        return best != int.MaxValue;
    }

    private static long DistanceSquared(PixelRect area, PixelPoint p)
    {
        long dx = p.X < area.X ? area.X - p.X : p.X >= area.Right ? p.X - area.Right + 1 : 0;
        long dy = p.Y < area.Y ? area.Y - p.Y : p.Y >= area.Bottom ? p.Y - area.Bottom + 1 : 0;
        return dx * dx + dy * dy;
    }
}
