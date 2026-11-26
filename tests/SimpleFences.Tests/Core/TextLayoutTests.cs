using SimpleFences.Core.Conversion;

namespace SimpleFences.Tests.Core;

public sealed class TextLayoutTests
{
    private const string F = "Times New Roman";

    /// <summary>Words of one line starting at <paramref name="x"/>, each word 6 pt per letter, 4 pt apart.</summary>
    private static IEnumerable<TextWord> Line(string text, double x, double y, double size = 12, bool bold = false, string font = F)
    {
        foreach (string word in text.Split(' '))
        {
            double width = word.Length * size * 0.5;
            yield return new TextWord(word, x, y, width, size, font, size, bold);
            x += width + size * 0.3;
        }
    }

    [Fact]
    public void WrappedLinesBecomeOneParagraphAndHeadingsStayApart()
    {
        // A centred bold title, then a paragraph that wraps over three lines, then a short last line of another paragraph.
        var words = new List<TextWord>();
        words.AddRange(Line("THÔNG BÁO", 297, 60, 16, bold: true)); // centre 332, like the text block
        string full = "aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn oooo pppp qqqq rrrr ssss";
        words.AddRange(Line(full, 72, 110));
        words.AddRange(Line(full, 72, 126));
        words.AddRange(Line("kết thúc đoạn.", 72, 142));
        words.AddRange(Line("Đoạn mới.", 72, 172));

        var page = TextLayout.Paragraphs(new TextPage(595, 842, words));
        Assert.Equal(3, page.Paragraphs.Count);
        Assert.Equal(ParagraphAlign.Center, page.Paragraphs[0].Align);
        Assert.True(page.Paragraphs[0].Main.Bold);
        Assert.Equal(16, page.Paragraphs[0].Main.Size);
        Assert.EndsWith("kết thúc đoạn.", page.Paragraphs[1].Text);
        Assert.Equal(full + " " + full + " kết thúc đoạn.", page.Paragraphs[1].Text);
        Assert.Equal("Đoạn mới.", page.Paragraphs[2].Text);
        Assert.True(page.Paragraphs[2].SpaceBefore > 0);
        Assert.Equal(72, page.MarginLeft);
    }

    [Fact]
    public void ListItemsAndColumnsAreKept()
    {
        var words = new List<TextWord>();
        words.AddRange(Line("1. Mục một", 72, 100));
        words.AddRange(Line("2. Mục hai", 72, 116));
        words.AddRange(Line("Tên", 72, 150).Concat(Line("Tuổi", 300, 150)));
        var page = TextLayout.Paragraphs(new TextPage(595, 842, words));
        Assert.Equal(["1. Mục một", "2. Mục hai", "Tên\tTuổi"], page.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void TablesLineUpIntoColumnsAndTextStaysInTheFirstColumn()
    {
        var words = new List<TextWord>();
        words.AddRange(Line("Báo cáo doanh thu của các phòng ban trong năm nay rất tốt", 72, 60));
        words.AddRange(Line("STT", 72, 100).Concat(Line("Phòng ban", 140, 100)).Concat(Line("Kinh phí", 400, 100)));
        words.AddRange(Line("1", 74, 120).Concat(Line("Kế toán", 140, 120)).Concat(Line("1.500.000", 400, 120)));
        words.AddRange(Line("2", 74, 140).Concat(Line("Kinh doanh", 140, 140)).Concat(Line("980.000", 410, 140)));
        words.AddRange(Line("Giám đốc", 420, 200));

        var table = TextLayout.Table(new TextPage(595, 842, words));
        Assert.Equal(["Báo cáo doanh thu của các phòng ban trong năm nay rất tốt"], table[0]);
        Assert.Equal(["STT", "Phòng ban", "Kinh phí"], table[1]);
        Assert.Equal(["1", "Kế toán", "1.500.000"], table[2]);
        Assert.Equal("980.000", table[3][2]);
        Assert.Equal(["Giám đốc"], table[4]);
    }

    [Fact]
    public void NumbersAreReadLikeVietnameseAndEnglishDocumentsWriteThem()
    {
        Assert.Equal(1500000, TextLayout.Number("1.500.000"));
        Assert.Equal(1234.5, TextLayout.Number("1.234,5"));
        Assert.Equal(1234567.5, TextLayout.Number("1,234,567.5"));
        Assert.Equal(12.5, TextLayout.Number("12,5"));
        Assert.Equal(-3, TextLayout.Number("-3"));
        Assert.Null(TextLayout.Number("0123"));
        Assert.Null(TextLayout.Number("12%"));
        Assert.Null(TextLayout.Number("16/11/2026"));
        Assert.Equal("1.500.000", TextLayout.FixDigits("1.500.ooo"));
        Assert.Equal("ooo", TextLayout.FixDigits("ooo"));
        Assert.Equal("Hello", TextLayout.FixDigits("Hello"));
    }

    [Fact]
    public void OcrSizesAreEvenedOutPerLine()
    {
        var words = new List<TextWord>
        {
            new("Một", 72, 100, 30, 12, F, 12.6),
            new("dòng", 106, 100, 30, 12, F, 11.4, Bold: true),
            new("chữ", 140, 100, 30, 12, F, 12.1),
            new("Dòng", 72, 120, 30, 12, F, 12.4),
            new("hai", 106, 120, 30, 12, F, 11.9),
        };
        var smooth = TextLayout.Smooth(new TextPage(595, 842, words));
        Assert.Single(smooth.Words.Select(w => w.Size).Distinct());
        Assert.All(smooth.Words, w => Assert.False(w.Bold)); // one bold word of three in a line is noise

        // A guessed paper size with huge text is scaled to 12 pt body text.
        var big = TextLayout.Smooth(new TextPage(595, 842, words.Select(w => w with { Size = 40 }).ToList()), guessedSize: true);
        Assert.All(big.Words, w => Assert.Equal(12, w.Size));
    }
}
