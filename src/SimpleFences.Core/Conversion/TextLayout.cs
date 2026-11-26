using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SimpleFences.Core.Conversion;

/// <summary>
/// One recognised word on a page: position in points from the top-left corner, its font (family name, size in points)
/// and style. Comes from a PDF text layer or from OCR of an image.
/// </summary>
public sealed record TextWord(string Text, double X, double Y, double Width, double Height, string Font, double Size, bool Bold = false, bool Italic = false)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CenterY => Y + Height / 2;
}

/// <summary>All words of one page (sizes in points).</summary>
public sealed record TextPage(double Width, double Height, IReadOnlyList<TextWord> Words);

public enum ParagraphAlign
{
    Left,
    Center,
    Right,
    Justify,
}

/// <summary>A piece of a paragraph with one format. A tab separates columns that were far apart on the page.</summary>
public sealed record DocRun(string Text, string Font, double Size, bool Bold, bool Italic);

/// <summary>A rebuilt paragraph: lines that wrapped on the page are joined so the text reflows when edited.</summary>
public sealed class DocParagraph
{
    public List<DocRun> Runs { get; } = [];

    public ParagraphAlign Align { get; set; }

    /// <summary>Left indent in points (from the text block's left edge).</summary>
    public double Indent { get; set; }

    /// <summary>Extra space above in points (blank space on the page between paragraphs).</summary>
    public double SpaceBefore { get; set; }

    /// <summary>Tab stops in points from the left margin: where the columns of a table-like line start.</summary>
    public List<double> Tabs { get; } = [];

    public string Text => string.Concat(Runs.Select(r => r.Text));

    public DocRun Main => Runs.Count == 0 ? new DocRun(string.Empty, TextLayout.FallbackFont, 12, false, false)
        : Runs.GroupBy(r => (r.Font, r.Size, r.Bold, r.Italic)).OrderByDescending(g => g.Sum(r => r.Text.Length)).First().First();
}

/// <summary>A rebuilt page: paper size and margins in points, then the paragraphs top to bottom.</summary>
public sealed record DocPage(double Width, double Height, double MarginLeft, double MarginRight, double MarginTop, IReadOnlyList<DocParagraph> Paragraphs);

/// <summary>
/// Rebuilds editable text from positioned words: words → lines → paragraphs (for Word and plain text) or → rows and
/// columns (for Excel). Pure geometry, no rendering.
/// </summary>
public static partial class TextLayout
{
    /// <summary>Used when the font of the original cannot be found or is not installed.</summary>
    public const string FallbackFont = "Times New Roman";

    /// <summary>One line of words, left to right. <see cref="Segments"/> splits it where words are far apart (columns).</summary>
    public sealed class Line
    {
        public List<TextWord> Words { get; } = [];

        public double Top => Words.Min(w => w.Y);

        public double Bottom => Words.Max(w => w.Bottom);

        public double Left => Words[0].X;

        public double Right => Words.Max(w => w.Right);

        public double Height => Median(Words.Select(w => w.Height));

        public double Size => Median(Words.Select(w => w.Size));

        public bool Bold => Words.Count(w => w.Bold) * 2 > Words.Count;

        /// <summary>Groups of words separated by a gap wider than <paramref name="factor"/> × the line height.</summary>
        public List<List<TextWord>> Segments(double factor)
        {
            var result = new List<List<TextWord>> { new() { Words[0] } };
            double gap = Math.Max(Height, Size * 0.7) * factor;
            for (int i = 1; i < Words.Count; i++)
            {
                if (Words[i].X - Words[i - 1].Right > gap)
                {
                    result.Add([]);
                }

                result[^1].Add(Words[i]);
            }

            return result;
        }
    }

    /// <summary>Words on the same baseline band become one line (sorted top to bottom, then left to right).</summary>
    public static List<Line> Lines(IEnumerable<TextWord> words)
    {
        var lines = new List<Line>();
        foreach (var word in words.Where(w => w.Text.Trim().Length > 0).OrderBy(w => w.CenterY).ThenBy(w => w.X))
        {
            Line? best = null;
            double bestOverlap = 0;
            // Only the last few lines can still take a word (the list is sorted by height).
            for (int i = lines.Count - 1; i >= 0 && i >= lines.Count - 4; i--)
            {
                var line = lines[i];
                double top = line.Top, bottom = line.Bottom;
                double overlap = Math.Min(bottom, word.Bottom) - Math.Max(top, word.Y);
                double ratio = overlap / Math.Max(1e-6, Math.Min(word.Height, bottom - top));
                if (ratio > 0.5 && ratio > bestOverlap && !Collides(line, word))
                {
                    best = line;
                    bestOverlap = ratio;
                }
            }

            if (best is null)
            {
                best = new Line();
                lines.Add(best);
            }

            best.Words.Add(word);
        }

        foreach (var line in lines)
        {
            line.Words.Sort((a, b) => a.X.CompareTo(b.X));
        }

        lines.Sort((a, b) => a.Top.CompareTo(b.Top));
        return lines;
    }

    /// <summary>A word that overlaps another word of the line horizontally belongs to another line (superscripts aside).</summary>
    private static bool Collides(Line line, TextWord word) =>
        line.Words.Any(w => Math.Min(w.Right, word.Right) - Math.Max(w.X, word.X) > Math.Min(w.Width, word.Width) * 0.5);

    /// <summary>Paragraphs of a page, with margins taken from where the text sits on the page.</summary>
    public static DocPage Paragraphs(TextPage page)
    {
        var lines = Lines(page.Words);
        if (lines.Count == 0)
        {
            return new DocPage(page.Width, page.Height, 72, 72, 72, []);
        }

        double left = lines.Min(l => l.Left), right = lines.Max(l => l.Right);
        double normalGap = NormalGap(lines);
        var groups = new List<List<Line>>();
        foreach (var line in lines)
        {
            if (groups.Count == 0 || StartsParagraph(groups[^1][^1], line, left, right, groups[^1], normalGap))
            {
                groups.Add([]);
            }

            groups[^1].Add(line);
        }

        var paragraphs = new List<DocParagraph>();
        for (int i = 0; i < groups.Count; i++)
        {
            double gapAbove = i == 0 ? 0 : groups[i][0].Top - groups[i - 1][^1].Bottom;
            paragraphs.Add(Build(groups[i], left, right, gapAbove, normalGap));
        }

        double marginLeft = Math.Clamp(left, 18, 144);
        double marginRight = Math.Clamp(page.Width - right, 18, 144);
        if (marginLeft + marginRight > page.Width - 72)
        {
            marginLeft = marginRight = 36;
        }

        return new DocPage(page.Width, page.Height, marginLeft, marginRight, Math.Clamp(lines[0].Top, 18, 144), paragraphs);
    }

    /// <summary>Plain text of rebuilt pages: one paragraph per line, a blank line between pages.</summary>
    public static string PlainText(IEnumerable<DocPage> pages) =>
        string.Join(Environment.NewLine + Environment.NewLine, pages.Select(p => string.Join(Environment.NewLine, p.Paragraphs.Select(x => x.Text))));

    /// <summary>
    /// The usual space between two lines of the same paragraph on this page: the smaller half of the gaps between lines of
    /// about the same size (paragraph breaks are the larger gaps).
    /// </summary>
    private static double NormalGap(List<Line> lines)
    {
        var gaps = new List<double>();
        for (int i = 1; i < lines.Count; i++)
        {
            double gap = lines[i].Top - lines[i - 1].Bottom;
            if (gap > 0 && Math.Abs(lines[i].Size - lines[i - 1].Size) <= lines[i].Size * 0.15 && gap < lines[i].Size * 2)
            {
                gaps.Add(gap / Math.Max(1, lines[i].Size));
            }
        }

        if (gaps.Count < 2)
        {
            return 0.45; // a little under half the font size
        }

        gaps.Sort();
        return Math.Clamp(gaps[(gaps.Count - 1) / 3], 0.1, 1.0);
    }

    private static bool StartsParagraph(Line previous, Line line, double left, double right, List<Line> current, double normalGap)
    {
        double height = Math.Max(previous.Height, line.Height);
        double size = Math.Max(previous.Size, line.Size);
        double gap = line.Top - previous.Bottom;
        if (gap > Math.Max(normalGap * size * 1.6, size * 0.3) + size * 0.1 || gap < -height * 0.5)
        {
            return true; // blank space (or a line that is not below the previous one)
        }

        if (Math.Abs(line.Size - previous.Size) > Math.Max(previous.Size, line.Size) * 0.15 || line.Bold != previous.Bold)
        {
            return true; // heading → body
        }

        if (line.Segments(2.5).Count > 1 || previous.Segments(2.5).Count > 1)
        {
            return true; // table-like rows stay one per line
        }

        if (BulletStart().IsMatch(line.Words[0].Text) || (line.Words.Count > 1 && NumberStart().IsMatch(line.Words[0].Text)))
        {
            return true; // list item
        }

        // A line that ends well before the right edge ended its paragraph (it did not wrap).
        if (previous.Right < right - Math.Max(height * 3, (right - left) * 0.12))
        {
            return true;
        }

        // A centred block keeps going while the lines stay centred.
        bool prevCentered = IsCentered(previous, left, right);
        if (prevCentered != IsCentered(line, left, right) && current.Count > 0)
        {
            return true;
        }

        // Continuation lines start at the block's left edge (or the paragraph's own indent).
        double firstLeft = current[0].Left;
        return line.Left > Math.Max(firstLeft, current.Count > 1 ? current[1].Left : left) + height * 1.5;
    }

    private static bool IsCentered(Line line, double left, double right)
    {
        double margin = line.Height * 2;
        double leftGap = line.Left - left, rightGap = right - line.Right;
        return leftGap > margin && rightGap > margin && Math.Abs(leftGap - rightGap) < Math.Max(line.Height * 2.5, (right - left) * 0.05);
    }

    private static DocParagraph Build(List<Line> lines, double left, double right, double gapAbove, double normalGap)
    {
        var paragraph = new DocParagraph();
        double height = lines.Average(l => l.Height);
        var sb = new List<(TextWord Word, string Text)>();
        for (int li = 0; li < lines.Count; li++)
        {
            var segments = lines[li].Segments(2.5);
            if (li == 0)
            {
                paragraph.Tabs.AddRange(segments.Skip(1).Select(s => Math.Round(s[0].X - left, 1)));
            }

            for (int si = 0; si < segments.Count; si++)
            {
                for (int wi = 0; wi < segments[si].Count; wi++)
                {
                    var word = segments[si][wi];
                    string separator = sb.Count == 0 ? string.Empty : si > 0 && wi == 0 ? "\t" : " ";
                    if (li > 0 && si == 0 && wi == 0 && sb.Count > 0 && sb[^1].Text.EndsWith('-') && sb[^1].Text.Length > 1
                        && char.IsLetter(sb[^1].Text[^2]) && word.Text.Length > 0 && char.IsLower(word.Text[0]))
                    {
                        // A word cut at the end of a line: "trans-" + "lation".
                        sb[^1] = (sb[^1].Word, sb[^1].Text[..^1]);
                        separator = string.Empty;
                    }

                    sb.Add((word, separator + word.Text));
                }
            }
        }

        foreach (var (word, text) in sb)
        {
            var format = new DocRun(text, word.Font, RoundSize(word.Size), word.Bold, word.Italic);
            if (paragraph.Runs.Count > 0 && paragraph.Runs[^1] is var last
                && last.Font == format.Font && last.Size == format.Size && last.Bold == format.Bold && last.Italic == format.Italic)
            {
                paragraph.Runs[^1] = last with { Text = last.Text + text };
            }
            else
            {
                paragraph.Runs.Add(format);
            }
        }

        // Every line centred → centred; every line right-aligned → right; full lines ending flush right → justified.
        if (lines.All(l => IsCentered(l, left, right)))
        {
            paragraph.Align = ParagraphAlign.Center;
        }
        else if (lines.All(l => l.Left - left > (right - left) * 0.35 && right - l.Right < height * 1.5))
        {
            paragraph.Align = ParagraphAlign.Right;
        }
        else
        {
            paragraph.Align = lines.Count > 2 && lines.Take(lines.Count - 1).All(l => right - l.Right < height) ? ParagraphAlign.Justify : ParagraphAlign.Left;
            double indent = lines.Count > 1 ? lines.Skip(1).Min(l => l.Left) - left : lines[0].Left - left;
            paragraph.Indent = indent > height * 0.8 ? Math.Round(indent, 1) : 0;
        }

        paragraph.SpaceBefore = Math.Round(Math.Clamp(gapAbove - normalGap * lines[0].Size, 0, 48), 1);
        return paragraph;
    }

    /// <summary>
    /// Evens out what OCR measured word by word: every word of a line gets the line's size, sizes within 7% of each other
    /// become one size, and a line that is mostly bold (or mostly regular) becomes all bold (or all regular). When the
    /// paper size was only guessed (<paramref name="guessedSize"/>), sizes are scaled so the body text is 12 pt.
    /// </summary>
    public static TextPage Smooth(TextPage page, bool guessedSize = false)
    {
        var lines = Lines(page.Words);
        if (lines.Count == 0)
        {
            return page;
        }

        var lineSizes = lines.Select(l => Median(l.Words.Where(w => w.Text.Length >= 2).Select(w => w.Size).DefaultIfEmpty(l.Size))).ToList();
        // Clusters of similar sizes, weighted by how much text has each size.
        var order = Enumerable.Range(0, lines.Count).OrderBy(i => lineSizes[i]).ToList();
        var cluster = new int[lines.Count];
        var clusters = new List<List<int>>();
        foreach (int i in order)
        {
            if (clusters.Count == 0 || lineSizes[i] > lineSizes[clusters[^1][0]] * 1.07)
            {
                clusters.Add([]);
            }

            clusters[^1].Add(i);
            cluster[i] = clusters.Count - 1;
        }

        var clusterSize = clusters.Select(c =>
        {
            var weighted = c.SelectMany(i => Enumerable.Repeat(lineSizes[i], Math.Max(1, lines[i].Words.Sum(w => w.Text.Length)))).ToList();
            return Median(weighted);
        }).ToList();

        double factor = 1;
        if (guessedSize)
        {
            int body = Enumerable.Range(0, clusters.Count).OrderByDescending(c => clusters[c].Sum(i => lines[i].Words.Sum(w => w.Text.Length))).First();
            double bodySize = clusterSize[body];
            if (bodySize is > 0 and (< 9 or > 16))
            {
                factor = 12 / bodySize;
            }
        }

        var words = new List<TextWord>(page.Words.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            double size = RoundSize(clusterSize[cluster[i]] * factor);
            int bold = lines[i].Words.Count(w => w.Bold);
            bool? lineBold = bold * 10 >= lines[i].Words.Count * 6 ? true : bold * 10 <= lines[i].Words.Count * 4 ? false : null;
            words.AddRange(lines[i].Words.Select(w => w with { Text = FixDigits(w.Text), Size = size, Bold = lineBold ?? w.Bold }));
        }

        return page with { Words = words };
    }

    /// <summary>OCR often reads 0 as o in numbers: "1.500.ooo" → "1.500.000" (only in a word that has real digits).</summary>
    public static string FixDigits(string text) =>
        text.Any(char.IsDigit) && OcrNumber().IsMatch(text) ? text.Replace('o', '0').Replace('O', '0') : text;

    /// <summary>Sizes are rounded to half points, as Word stores them.</summary>
    public static double RoundSize(double size) => Math.Clamp(Math.Round(size * 2, MidpointRounding.AwayFromZero) / 2, 5, 96);

    // ---- Tables (Excel) -------------------------------------------------------------------------------------------

    /// <summary>
    /// Rows and columns of a page: each line is a row, words far apart are different cells, and cells are lined up into
    /// columns by where they sit horizontally (taken from the rows that have several cells).
    /// </summary>
    public static List<List<string>> Table(TextPage page)
    {
        var lines = Lines(page.Words);
        if (lines.Count == 0)
        {
            return [];
        }

        var rows = lines.Select(l => l.Segments(1.5).Select(s => (Left: s[0].X, Right: s.Max(w => w.Right), Text: string.Join(" ", s.Select(w => w.Text)))).ToList()).ToList();
        double blockWidth = Math.Max(1, lines.Max(l => l.Right) - lines.Min(l => l.Left));

        // A table row has several cells, none of them as wide as running text, and sits in a run of at least two such
        // rows with about as many cells. Other lines (titles, paragraphs, a signature) are one cell in the first column,
        // even where OCR left a gap for a word it could not read.
        bool Cells(List<(double Left, double Right, string Text)> row) => row.Count > 1 && row.All(c => c.Right - c.Left < blockWidth * 0.4);
        bool Alike(int a, int b) => Cells(rows[a]) && Cells(rows[b]) && Math.Abs(rows[a].Count - rows[b].Count) <= 1;
        var tableRows = new HashSet<List<(double Left, double Right, string Text)>>(
            Enumerable.Range(0, rows.Count).Where(i => (i > 0 && Alike(i - 1, i)) || (i + 1 < rows.Count && Alike(i, i + 1))).Select(i => rows[i]));
        bool IsTableRow(List<(double Left, double Right, string Text)> row) => tableRows.Contains(row);

        // Column bands from table rows: overlapping cells share a column.
        var bands = new List<(double Left, double Right)>();
        foreach (var cell in rows.Where(IsTableRow).SelectMany(r => r).OrderBy(c => c.Left))
        {
            int hit = bands.FindIndex(b => Math.Min(b.Right, cell.Right) - Math.Max(b.Left, cell.Left) > 0);
            if (hit >= 0)
            {
                bands[hit] = (Math.Min(bands[hit].Left, cell.Left), Math.Max(bands[hit].Right, cell.Right));
            }
            else
            {
                bands.Add((cell.Left, cell.Right));
            }
        }

        bands = MergeBands(bands);
        var table = new List<List<string>>();
        foreach (var row in rows)
        {
            var cells = new List<string>();
            if (!IsTableRow(row))
            {
                table.Add([string.Join(" ", row.Select(c => c.Text))]);
                continue;
            }

            foreach (var cell in row)
            {
                int column = bands.Count == 0 ? 0 : BestBand(bands, cell.Left, cell.Right);
                while (cells.Count <= column)
                {
                    cells.Add(string.Empty);
                }

                cells[column] = cells[column].Length == 0 ? cell.Text : cells[column] + " " + cell.Text;
            }

            table.Add(cells);
        }

        return table;
    }

    private static List<(double Left, double Right)> MergeBands(List<(double Left, double Right)> bands)
    {
        bands.Sort((a, b) => a.Left.CompareTo(b.Left));
        var merged = new List<(double Left, double Right)>();
        foreach (var band in bands)
        {
            if (merged.Count > 0 && band.Left < merged[^1].Right)
            {
                merged[^1] = (merged[^1].Left, Math.Max(merged[^1].Right, band.Right));
            }
            else
            {
                merged.Add(band);
            }
        }

        return merged;
    }

    private static int BestBand(List<(double Left, double Right)> bands, double left, double right)
    {
        int best = 0;
        double bestScore = double.NegativeInfinity;
        for (int i = 0; i < bands.Count; i++)
        {
            double overlap = Math.Min(bands[i].Right, right) - Math.Max(bands[i].Left, left);
            double score = overlap > 0 ? overlap : -Math.Min(Math.Abs(bands[i].Left - left), Math.Abs(bands[i].Right - right));
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }

        return best;
    }

    /// <summary>
    /// A cell that is clearly a number ("1.234.567", "1,234.5", "12,5", "-3") as a value Excel can compute with; anything
    /// else (codes with leading zeros, dates, "12%", phone numbers) stays text.
    /// </summary>
    public static double? Number(string text)
    {
        string s = text.Trim().Replace(" ", string.Empty);
        if (s.Length == 0 || s.Length > 18 || (s.Length > 1 && s[0] == '0' && char.IsDigit(s[1])))
        {
            return null;
        }

        string normalized;
        if (PlainInteger().IsMatch(s))
        {
            normalized = s;
        }
        else if (DotThousands().IsMatch(s))
        {
            normalized = s.Replace(".", string.Empty).Replace(',', '.'); // 1.234.567,5 (Vietnamese)
        }
        else if (CommaThousands().IsMatch(s))
        {
            normalized = s.Replace(",", string.Empty); // 1,234,567.5
        }
        else if (CommaDecimal().IsMatch(s))
        {
            normalized = s.Replace(',', '.'); // 12,5
        }
        else if (DotDecimal().IsMatch(s))
        {
            normalized = s;
        }
        else
        {
            return null;
        }

        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
    }

    private static double Median(IEnumerable<double> values)
    {
        var list = values.OrderBy(v => v).ToList();
        return list.Count == 0 ? 0 : list.Count % 2 == 1 ? list[list.Count / 2] : (list[list.Count / 2 - 1] + list[list.Count / 2]) / 2;
    }

    [GeneratedRegex(@"^[•●○■□▪◦\-–—*+✓✔➢►]$")]
    private static partial Regex BulletStart();

    [GeneratedRegex(@"^(\d{1,3}|[a-zA-Z]|[IVXivx]{1,5})[.)]$")]
    private static partial Regex NumberStart();

    [GeneratedRegex(@"^-?\d+$")]
    private static partial Regex PlainInteger();

    [GeneratedRegex(@"^-?[\doO]+([.,][\doO]+)*[.,]?$")]
    private static partial Regex OcrNumber();

    [GeneratedRegex(@"^-?\d{1,3}(\.\d{3})+(,\d+)?$")]
    private static partial Regex DotThousands();

    [GeneratedRegex(@"^-?\d{1,3}(,\d{3})+(\.\d+)?$")]
    private static partial Regex CommaThousands();

    [GeneratedRegex(@"^-?\d+,\d{1,2}$")]
    private static partial Regex CommaDecimal();

    [GeneratedRegex(@"^-?\d+\.\d+$")]
    private static partial Regex DotDecimal();
}
