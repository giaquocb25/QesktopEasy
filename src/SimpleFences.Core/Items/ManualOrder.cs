namespace SimpleFences.Core.Items;

/// <summary>Bounds of one tile in the coordinates of the panel that lays the tiles out in rows.</summary>
public readonly record struct TileBounds(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;
}

/// <summary>Where a drop lands among the tiles (gap index) and where the insertion bar is drawn.</summary>
public readonly record struct InsertionPoint(int Index, double MarkerX, double MarkerY, double MarkerHeight);

/// <summary>The user's own item order inside a box ("drag to arrange").</summary>
public static class ManualOrder
{
    public const int MaxEntries = 5000;

    /// <summary>Keeps plain file names only (no paths), without duplicates.</summary>
    public static List<string> Sanitize(IEnumerable<string?> names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (string? name in names)
        {
            if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                continue;
            }

            if (seen.Add(name) && result.Count < MaxEntries)
            {
                result.Add(name);
            }
        }

        return result;
    }

    /// <summary>
    /// Moves <paramref name="moving"/> to the gap <paramref name="insertIndex"/> of <paramref name="current"/>
    /// (0 = before the first item, Count = after the last). Moved items keep their relative order; names not
    /// in <paramref name="current"/> (items just added to the box) are inserted there too.
    /// </summary>
    public static List<string> Move(IReadOnlyList<string> current, IEnumerable<string> moving, int insertIndex)
    {
        var movingList = Sanitize(moving);
        var movingSet = new HashSet<string>(movingList, StringComparer.OrdinalIgnoreCase);
        insertIndex = Math.Clamp(insertIndex, 0, current.Count);

        var rest = new List<string>(current.Count + movingList.Count);
        var moved = new List<string>(movingList.Count);
        int movedBeforeGap = 0;
        for (int i = 0; i < current.Count; i++)
        {
            if (movingSet.Contains(current[i]))
            {
                moved.Add(current[i]);
                if (i < insertIndex)
                {
                    movedBeforeGap++;
                }
            }
            else
            {
                rest.Add(current[i]);
            }
        }

        var known = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
        moved.AddRange(movingList.Where(n => !known.Contains(n)));

        rest.InsertRange(Math.Clamp(insertIndex - movedBeforeGap, 0, rest.Count), moved);
        return rest;
    }

    /// <summary>
    /// Finds the gap nearest to a point among tiles laid out left-to-right in rows (like a WrapPanel).
    /// The bar is drawn on the left edge of the tile after the gap, or the right edge of the last tile of a row.
    /// </summary>
    public static InsertionPoint FindInsertion(IReadOnlyList<TileBounds> tiles, double x, double y)
    {
        if (tiles.Count == 0)
        {
            return new InsertionPoint(0, 0, 0, 0);
        }

        int rowStart = 0;
        while (rowStart < tiles.Count)
        {
            int rowEnd = rowStart;
            double top = tiles[rowStart].Y, bottom = tiles[rowStart].Bottom;
            while (rowEnd + 1 < tiles.Count && tiles[rowEnd + 1].X > tiles[rowEnd].X)
            {
                rowEnd++;
                top = Math.Min(top, tiles[rowEnd].Y);
                bottom = Math.Max(bottom, tiles[rowEnd].Bottom);
            }

            if (y < bottom)
            {
                for (int i = rowStart; i <= rowEnd; i++)
                {
                    if (x < tiles[i].X + tiles[i].Width / 2)
                    {
                        return new InsertionPoint(i, tiles[i].X, top, bottom - top);
                    }
                }

                return new InsertionPoint(rowEnd + 1, tiles[rowEnd].Right, top, bottom - top);
            }

            rowStart = rowEnd + 1;
        }

        // Below every row: after the last item.
        var last = tiles[^1];
        return new InsertionPoint(tiles.Count, last.Right, last.Y, last.Height);
    }
}
