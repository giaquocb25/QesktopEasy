using System.Globalization;
using System.Windows;
using System.Windows.Media;
using SimpleFences.Core.Conversion;

namespace SimpleFences.App.Services.Conversion;

/// <summary>
/// Finds which common font a scanned or photographed text was printed in: sample words are drawn in each candidate font,
/// squeezed onto the word's ink box, and compared with the ink of the picture (shape and width). The best match wins when
/// it is clearly a match; otherwise the text gets <see cref="TextLayout.FallbackFont"/>. Also tells bold words and the
/// font size in pixels. Pure computation on a grey picture (no screen, no UI thread).
/// </summary>
internal static class FontMatcher
{
    public readonly record struct Word(string Text, Rect Box);

    /// <param name="Family">Installed font family to use.</param>
    /// <param name="Detected">False when no candidate matched well (then <paramref name="Family"/> is the fallback).</param>
    /// <param name="EmPixels">Font size of each word in pixels of the picture (0 = unknown).</param>
    /// <param name="Bold">Whether each word looks bold.</param>
    public sealed record Result(string Family, bool Detected, double[] EmPixels, bool[] Bold);

    /// <summary>Fonts most documents are printed in (only installed ones are tried).</summary>
    private static readonly string[] Candidates =
        ["Times New Roman", "Arial", "Calibri", "Cambria", "Tahoma", "Verdana", "Segoe UI", "Courier New", "Georgia"];

    private const int GridHeight = 24;

    /// <summary>A font is taken when its mean score is this good…</summary>
    private const double SureScore = 0.5;

    /// <summary>…or at least this good and clearly ahead of the next font (OCR misreads lower every font's score alike).</summary>
    private const double MinScore = 0.37, MinLead = 0.015;

    public static Result Analyze(byte[] gray, int width, int height, IReadOnlyList<Word> words)
    {
        var crops = new Crop?[words.Count];
        for (int i = 0; i < words.Count; i++)
        {
            crops[i] = Crop.From(gray, width, height, words[i].Box);
        }

        var families = Candidates.Where(InstalledFonts.Has).ToList();
        if (!families.Contains(TextLayout.FallbackFont))
        {
            families.Insert(0, TextLayout.FallbackFont);
        }

        // Longer words with enough pixels tell fonts apart best. Only words of letters: OCR reads them most reliably, and
        // words without accents first (an OCR without the Vietnamese pack misreads accented letters).
        var samples = Enumerable.Range(0, words.Count)
            .Where(i => crops[i] is { } c && c.InkHeight >= 10 && words[i].Text.Length >= 3 && words[i].Text.All(char.IsLetter))
            .OrderByDescending(i => words[i].Text.All(char.IsAscii) ? 1 : 0)
            .ThenByDescending(i => words[i].Text.Length * Math.Min(crops[i]!.InkHeight, 40))
            .Take(24)
            .ToList();

        string family = TextLayout.FallbackFont;
        bool detected = false;
        if (samples.Count >= 2)
        {
            var scores = families.ToDictionary(f => f, _ => 0.0);
            foreach (int i in samples)
            {
                foreach (string f in families)
                {
                    scores[f] += Math.Max(Score(words[i].Text, crops[i]!, f, bold: false), Score(words[i].Text, crops[i]!, f, bold: true));
                }
            }

            var ranked = scores.OrderByDescending(kv => kv.Value).Select(kv => (kv.Key, Mean: kv.Value / samples.Count)).ToList();
            var best = ranked[0];
            double lead = ranked.Count > 1 ? best.Mean - ranked[1].Mean : best.Mean;
            if (best.Mean >= SureScore || (best.Mean >= MinScore && lead >= MinLead))
            {
                family = best.Key;
                detected = true;
            }
        }

        var em = new double[words.Count];
        var boldWords = new bool[words.Count];
        for (int i = 0; i < words.Count; i++)
        {
            if (crops[i] is not { } crop || words[i].Text.Trim().Length == 0)
            {
                continue;
            }

            var regular = Glyphs(words[i].Text, family, bold: false);
            if (regular is null)
            {
                continue;
            }

            em[i] = crop.InkHeight / (regular.Bounds.Height / 100.0);
            if (words[i].Text.Count(char.IsLetter) >= 2 && crop.InkHeight >= 8 && Glyphs(words[i].Text, family, bold: true) is { } heavy)
            {
                // Stroke thickness tells bold apart even when OCR misread an accent (which changes the shape, not the strokes).
                double actual = crop.Stroke / em[i];
                double thin = StrokeWidth(regular, crop.InkHeight) / em[i], thick = StrokeWidth(heavy, crop.InkHeight) / em[i];
                // Scans and photos look a little heavier than the drawn letters, so the line sits below half way.
                boldWords[i] = thick > thin && actual >= thin + (thick - thin) * 0.42;
            }
        }

        return new Result(family, detected, em, boldWords);
    }

    /// <summary>Similarity 0–1 of a word drawn in a font with its picture (overlap of ink, minus a penalty for width).</summary>
    private static double Score(string text, Crop crop, string family, bool bold)
    {
        var glyphs = Glyphs(text, family, bold);
        if (glyphs is null || glyphs.Bounds.Height <= 0 || glyphs.Bounds.Width <= 0)
        {
            return 0;
        }

        var rendered = Raster(glyphs, crop.GridWidth, GridHeight);
        double both = 0, either = 0;
        for (int k = 0; k < rendered.Length; k++)
        {
            both += Math.Min(rendered[k], crop.Grid[k]);
            either += Math.Max(rendered[k], crop.Grid[k]);
        }

        double overlap = either <= 0 ? 0 : both / either;
        double natural = glyphs.Bounds.Width / glyphs.Bounds.Height;
        double actual = (double)crop.InkWidth / crop.InkHeight;
        return overlap * Math.Exp(-2.5 * Math.Abs(Math.Log(actual / natural)));
    }

    /// <summary>Median width (pixels) of the ink runs across each row when the outline is drawn <paramref name="height"/> pixels tall.</summary>
    private static double StrokeWidth(Outline outline, int height)
    {
        int width = Math.Clamp((int)Math.Round(height * outline.Bounds.Width / outline.Bounds.Height), 2, 2000);
        var grid = Raster(outline, width, height);
        var runs = new List<int>();
        for (int y = 0; y < height; y++)
        {
            int run = 0;
            for (int x = 0; x <= width; x++)
            {
                if (x < width && grid[y * width + x] >= 0.5f)
                {
                    run++;
                }
                else if (run > 0)
                {
                    runs.Add(run);
                    run = 0;
                }
            }
        }

        return TrimmedMean(runs);
    }

    /// <summary>Mean of the shorter three quarters of the runs: the stems (long runs are horizontal bars), to a fraction of a pixel.</summary>
    internal static double TrimmedMean(List<int> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        values.Sort();
        int keep = Math.Max(1, values.Count * 3 / 4);
        return values.Take(keep).Average();
    }

    private sealed record Outline(List<(double X0, double Y0, double X1, double Y1)> Edges, Rect Bounds);

    [ThreadStatic]
    private static Dictionary<(string, string, bool), Outline?>? t_cache;

    /// <summary>The text's outline at 100 px, flattened to straight edges (cached per thread).</summary>
    private static Outline? Glyphs(string text, string family, bool bold)
    {
        t_cache ??= [];
        if (t_cache.Count > 4000)
        {
            t_cache.Clear();
        }

        if (t_cache.TryGetValue((text, family, bold), out var cached))
        {
            return cached;
        }

        Outline? outline = null;
        var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 100, Brushes.Black, 1.0);
        var geometry = formatted.BuildGeometry(new Point(0, 0));
        if (!geometry.Bounds.IsEmpty)
        {
            var flat = geometry.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute);
            var edges = new List<(double, double, double, double)>();
            foreach (var figure in flat.Figures)
            {
                var start = figure.StartPoint;
                var last = start;
                foreach (var segment in figure.Segments)
                {
                    IEnumerable<Point> points = segment switch
                    {
                        PolyLineSegment poly => poly.Points,
                        LineSegment line => [line.Point],
                        _ => [],
                    };
                    foreach (var p in points)
                    {
                        edges.Add((last.X, last.Y, p.X, p.Y));
                        last = p;
                    }
                }

                edges.Add((last.X, last.Y, start.X, start.Y));
            }

            outline = new Outline(edges, flat.Bounds);
        }

        t_cache[(text, family, bold)] = outline;
        return outline;
    }

    /// <summary>Coverage 0–1 of each cell when the outline is stretched over a <paramref name="w"/>×<paramref name="h"/> grid (non-zero fill, 2×2 samples per cell).</summary>
    private static float[] Raster(Outline outline, int w, int h)
    {
        var grid = new float[w * h];
        var b = outline.Bounds;
        double sx = 2.0 * w / b.Width, sy = 2.0 * h / b.Height;
        var crossings = new List<(double X, int Dir)>();
        for (int row = 0; row < 2 * h; row++)
        {
            double y = row + 0.5;
            crossings.Clear();
            foreach (var (x0r, y0r, x1r, y1r) in outline.Edges)
            {
                double y0 = (y0r - b.Y) * sy, y1 = (y1r - b.Y) * sy;
                if ((y0 <= y && y < y1) || (y1 <= y && y < y0))
                {
                    double x0 = (x0r - b.X) * sx, x1 = (x1r - b.X) * sx;
                    crossings.Add((x0 + (y - y0) * (x1 - x0) / (y1 - y0), y1 > y0 ? 1 : -1));
                }
            }

            crossings.Sort((a, c) => a.X.CompareTo(c.X));
            int winding = 0;
            for (int k = 0; k < crossings.Count - 1; k++)
            {
                winding += crossings[k].Dir;
                if (winding == 0)
                {
                    continue;
                }

                int from = Math.Max(0, (int)Math.Ceiling(crossings[k].X - 0.5));
                int to = Math.Min(2 * w - 1, (int)Math.Ceiling(crossings[k + 1].X - 0.5) - 1);
                for (int col = from; col <= to; col++)
                {
                    grid[(row / 2) * w + col / 2] += 0.25f;
                }
            }
        }

        return grid;
    }

    /// <summary>The ink of one word: tight box around the dark pixels, averaged onto a grid of the same shape as the glyph grid.</summary>
    private sealed class Crop
    {
        public required float[] Grid { get; init; }

        public required int GridWidth { get; init; }

        public required int InkWidth { get; init; }

        public required int InkHeight { get; init; }

        /// <summary>Median width of the ink runs across the rows (stroke thickness in pixels).</summary>
        public required double Stroke { get; init; }

        public static Crop? From(byte[] gray, int width, int height, Rect box)
        {
            int x0 = Math.Clamp((int)Math.Floor(box.X) - 1, 0, width - 1), y0 = Math.Clamp((int)Math.Floor(box.Y) - 1, 0, height - 1);
            int x1 = Math.Clamp((int)Math.Ceiling(box.Right) + 1, 0, width), y1 = Math.Clamp((int)Math.Ceiling(box.Bottom) + 1, 0, height);
            int cw = x1 - x0, ch = y1 - y0;
            if (cw < 3 || ch < 4)
            {
                return null;
            }

            // Otsu threshold inside the box; the smaller class is the ink (dark text on light paper, or the reverse).
            var histogram = new int[256];
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    histogram[gray[y * width + x]]++;
                }
            }

            int threshold = Otsu(histogram, cw * ch);
            int dark = 0;
            for (int v = 0; v <= threshold; v++)
            {
                dark += histogram[v];
            }

            bool darkInk = dark <= cw * ch * 0.6;
            bool Ink(int x, int y) => darkInk ? gray[y * width + x] <= threshold : gray[y * width + x] > threshold;

            int left = x1, right = x0 - 1, top = y1, bottom = y0 - 1;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    if (Ink(x, y))
                    {
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }
                }
            }

            int iw = right - left + 1, ih = bottom - top + 1;
            if (iw < 2 || ih < 4)
            {
                return null;
            }

            var runs = new List<int>();
            for (int y = top; y <= bottom; y++)
            {
                int run = 0;
                for (int x = left; x <= right + 1; x++)
                {
                    if (x <= right && Ink(x, y))
                    {
                        run++;
                    }
                    else if (run > 0)
                    {
                        runs.Add(run);
                        run = 0;
                    }
                }
            }

            int gw = Math.Clamp((int)Math.Round(GridHeight * (double)iw / ih), 2, 240);
            var sum = new float[gw * GridHeight];
            var count = new int[gw * GridHeight];
            for (int y = top; y <= bottom; y++)
            {
                int gy = Math.Min(GridHeight - 1, (y - top) * GridHeight / ih);
                for (int x = left; x <= right; x++)
                {
                    int gx = Math.Min(gw - 1, (x - left) * gw / iw);
                    int k = gy * gw + gx;
                    count[k]++;
                    if (Ink(x, y))
                    {
                        sum[k]++;
                    }
                }
            }

            for (int k = 0; k < sum.Length; k++)
            {
                sum[k] = count[k] == 0 ? 0 : sum[k] / count[k];
            }

            // Small pictures leave grid cells without a pixel: copy the nearest row above.
            for (int k = gw; k < sum.Length; k++)
            {
                if (count[k] == 0)
                {
                    sum[k] = sum[k - gw];
                }
            }

            return new Crop { Grid = sum, GridWidth = gw, InkWidth = iw, InkHeight = ih, Stroke = TrimmedMean(runs) };
        }

        private static int Otsu(int[] histogram, int total)
        {
            double sum = 0;
            for (int i = 0; i < 256; i++)
            {
                sum += i * (double)histogram[i];
            }

            double sumBack = 0, best = -1;
            int weightBack = 0, threshold = 127;
            for (int t = 0; t < 256; t++)
            {
                weightBack += histogram[t];
                if (weightBack == 0)
                {
                    continue;
                }

                int weightFore = total - weightBack;
                if (weightFore == 0)
                {
                    break;
                }

                sumBack += t * (double)histogram[t];
                double meanBack = sumBack / weightBack, meanFore = (sum - sumBack) / weightFore;
                double between = (double)weightBack * weightFore * (meanBack - meanFore) * (meanBack - meanFore);
                if (between > best)
                {
                    best = between;
                    threshold = t;
                }
            }

            return threshold;
        }
    }
}

/// <summary>Installed font families, and the installed family a PDF font name refers to ("ABCDEF+TimesNewRomanPS-BoldMT" → Times New Roman, bold).</summary>
internal static class InstalledFonts
{
    private static readonly Lazy<Dictionary<string, string>> s_families = new(() =>
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in Fonts.SystemFontFamilies)
        {
            foreach (string name in family.FamilyNames.Values.Append(family.Source))
            {
                map.TryAdd(Key(name), family.Source.Split(',')[0].Trim());
            }
        }

        return map;
    });

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["helvetica"] = "Arial",
        ["arialmt"] = "Arial",
        ["times"] = "Times New Roman",
        ["timesroman"] = "Times New Roman",
        ["timesnewromanps"] = "Times New Roman",
        ["courier"] = "Courier New",
        ["couriernewps"] = "Courier New",
        ["symbol"] = "Symbol",
    };

    public static bool Has(string family) => s_families.Value.ContainsKey(Key(family));

    /// <summary>Installed family for a PDF font name (null = not installed), and the style the name says.</summary>
    public static (string? Family, bool Bold, bool Italic) FromPdfName(string? pdfName)
    {
        if (string.IsNullOrWhiteSpace(pdfName))
        {
            return (null, false, false);
        }

        string name = pdfName;
        int plus = name.IndexOf('+');
        if (plus is > 0 and <= 7)
        {
            name = name[(plus + 1)..]; // subset prefix
        }

        int cut = name.IndexOfAny(['-', ',']);
        string family = cut > 0 ? name[..cut] : name;
        string style = cut > 0 ? name[(cut + 1)..] : string.Empty;
        bool bold = Contains(name, "bold") || Contains(name, "black") || Contains(name, "heavy") || Contains(name, "semibold") || Contains(name, "demi");
        bool italic = Contains(name, "italic") || Contains(name, "oblique");

        var families = s_families.Value;
        foreach (string candidate in new[] { family + style, family, Strip(family) })
        {
            string key = Key(candidate);
            if (families.TryGetValue(key, out string? found))
            {
                return (found, bold, italic);
            }

            if (Aliases.TryGetValue(key, out string? alias) && families.ContainsKey(Key(alias)))
            {
                return (alias, bold, italic);
            }
        }

        return (null, bold, italic);
    }

    private static string Strip(string family)
    {
        foreach (string suffix in new[] { "PSMT", "MT", "PS", "Std", "Pro" })
        {
            if (family.EndsWith(suffix, StringComparison.Ordinal) && family.Length > suffix.Length + 2)
            {
                return family[..^suffix.Length];
            }
        }

        return family;
    }

    private static bool Contains(string s, string part) => s.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static string Key(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
