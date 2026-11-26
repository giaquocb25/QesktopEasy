using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SimpleFences.App.Services.Conversion;
using SimpleFences.Core.Conversion;
using SimpleFences.App.ViewModels;

namespace SimpleFences.Tests.App;

public sealed class ConverterTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void PageListsAreParsedLikePeopleWriteThem()
    {
        Assert.Equal([1, 2, 3, 5, 8, 9, 10], PageRanges.Parse("1-3, 5, 8-", 10));
        Assert.Equal([3, 1, 2], PageRanges.Parse("3,1,2", 3));
        Assert.Equal([1, 2, 3, 4], PageRanges.Parse("-4", 10));
        Assert.Equal([4, 3, 2], PageRanges.Parse("4–2", 10));
        Assert.Equal(Enumerable.Range(1, 5), PageRanges.Parse("  ", 5));
        Assert.Equal([2, 4, 5], PageRanges.Complement("1;3", 5));
        Assert.Equal(2, PageRanges.ParseGroups("1-2, 3-5", 5).Count);
        Assert.Throws<FormatException>(() => PageRanges.Parse("12", 10));
        Assert.Throws<FormatException>(() => PageRanges.Parse("a-b", 10));
    }

    [Fact]
    public void ToolsAreSuggestedForTheDroppedFiles()
    {
        var pdf = ConvertTools.For(["a.pdf", "b.PDF"]).Select(t => t.Id).ToList();
        Assert.Contains("merge", pdf);
        Assert.Contains("pdf2jpg", pdf);
        Assert.DoesNotContain("img2pdf", pdf);
        var images = ConvertTools.For(["a.jpg", "b.png"]).Select(t => t.Id).ToList();
        Assert.Contains("img2pdf", images);
        Assert.Contains("ocr", images);
        Assert.DoesNotContain(ConvertTools.For(["a.pdf", "b.jpg"]), t => t.Id == "merge");
    }

    [Fact]
    public async Task OrganizeToolsProduceTheRightPages()
    {
        string a = MakePdf("a.pdf", 3), b = MakePdf("b.pdf", 2);
        var merged = await Run("merge", [a, b]);
        Assert.Equal(5, Pages(merged.Outputs[0]));
        Assert.EndsWith(".pdf", merged.Outputs[0]);

        var split = await Run("split", [a]);
        Assert.Equal(3, split.Outputs.Count);
        var grouped = await Run("split", [a], new ConvertOptions { Pages = "1-2, 3" });
        Assert.Equal([2, 1], grouped.Outputs.Select(Pages));

        Assert.Equal(2, Pages((await Run("extract", [a], new ConvertOptions { Pages = "1,3" })).Outputs[0]));
        Assert.Equal(1, Pages((await Run("delete", [a], new ConvertOptions { Pages = "1-2" })).Outputs[0]));
        await Assert.ThrowsAsync<ConvertException>(() => Run("delete", [a], new ConvertOptions { Pages = "1-3" }));

        var rotated = (await Run("rotate", [a], new ConvertOptions { Angle = 90, Pages = "2" })).Outputs[0];
        using (var doc = PdfReader.Open(rotated, PdfDocumentOpenMode.Import))
        {
            Assert.Equal(0, doc.Pages[0].Rotate);
            Assert.Equal(90, doc.Pages[1].Rotate);
        }

        Assert.Equal(3, Pages(a)); // the input is never changed
        Assert.Equal(3, Pages((await Run("reorder", [a], new ConvertOptions { Pages = "3,2,1" })).Outputs[0]));
    }

    [Fact]
    public async Task OutputsNeverOverwriteExistingFiles()
    {
        string a = MakePdf("a.pdf", 1);
        var first = (await Run("pagenum", [a])).Outputs[0];
        var second = (await Run("pagenum", [a])).Outputs[0];
        Assert.NotEqual(first, second);
        Assert.True(File.Exists(first) && File.Exists(second));
    }

    [Fact]
    public async Task EditAndSecurityTools()
    {
        string a = MakePdf("a.pdf", 2);
        Assert.Equal(2, Pages((await Run("watermark", [a], new ConvertOptions { Text = "BẢN NHÁP" })).Outputs[0]));
        await Assert.ThrowsAsync<ConvertException>(() => Run("watermark", [a], new ConvertOptions { Text = " " }));

        string locked = (await Run("protect", [a], new ConvertOptions { Password = "1234" })).Outputs[0];
        await Assert.ThrowsAsync<ConvertException>(() => Run("extract", [locked], new ConvertOptions { Pages = "1" }));
        await Assert.ThrowsAsync<ConvertException>(() => Run("unlock", [locked], new ConvertOptions { Password = "nope" }));
        string unlocked = (await Run("unlock", [locked], new ConvertOptions { Password = "1234" })).Outputs[0];
        Assert.Equal(2, Pages(unlocked)); // opens without a password
    }

    [Fact]
    public async Task TextComesOutOfAndGoesIntoPdf()
    {
        string txt = _temp.File("ghi chu.txt", "Xin chào Việt Nam\nDòng thứ hai " + new string('x', 400));
        string pdf = (await Run("txt2pdf", [txt])).Outputs[0];
        Assert.True(Pages(pdf) >= 1);

        string back = (await Run("pdf2txt", [pdf])).Outputs[0];
        string text = File.ReadAllText(back);
        Assert.Contains("Xin chào Việt Nam", text);
    }

    [Fact]
    public async Task ImagesConvertAndBecomeAPdf()
    {
        string png = MakePng("anh.png", 400, 300);
        string jpg = (await Run("imgconvert", [png], new ConvertOptions { ImageFormat = "jpg", Quality = 80 })).Outputs[0];
        Assert.EndsWith(".jpg", jpg);
        string small = (await Run("imgresize", [png], new ConvertOptions { MaxSize = 100 })).Outputs[0];
        Assert.Equal(100, Decode(small).PixelWidth);

        string pdf = (await Run("img2pdf", [png, jpg])).Outputs[0];
        Assert.Equal(2, Pages(pdf));
    }

    [Fact]
    public async Task PdfPagesRenderToImagesWithWindows()
    {
        string a = MakePdf("a.pdf", 2);
        var result = await Run("pdf2png", [a], new ConvertOptions { Dpi = 72 });
        Assert.Equal(2, result.Outputs.Count);
        Assert.True(Decode(result.Outputs[0]).PixelWidth > 100);
    }

    [Fact]
    public void WordDocumentKeepsFontsSizesAndAlignment()
    {
        var title = new DocParagraph { Align = ParagraphAlign.Center };
        title.Runs.Add(new DocRun("THÔNG BÁO", "Arial", 16, true, false));
        var body = new DocParagraph { Indent = 18, SpaceBefore = 6 };
        body.Runs.Add(new DocRun("Hai <&>\u0001\tcột", "Times New Roman", 13, false, true));
        string path = _temp.Combine("x.docx");
        DocxWriter.Write(path, [new DocPage(595.3, 841.9, 70, 60, 50, [title, body]), new DocPage(595.3, 841.9, 70, 60, 50, [body])]);

        string doc = Entry(path, "word/document.xml");
        System.Xml.Linq.XDocument.Parse(doc);
        System.Xml.Linq.XDocument.Parse(Entry(path, "word/styles.xml"));
        Assert.Contains("Hai &lt;&amp;&gt;", doc);
        Assert.Contains("<w:jc w:val=\"center\"/>", doc);
        Assert.Contains("w:ascii=\"Arial\"", doc);
        Assert.Contains("<w:b/>", doc);
        Assert.Contains("<w:i/>", doc);
        Assert.Contains("<w:sz w:val=\"32\"/>", doc); // 16 pt
        Assert.Contains("<w:tab/>", doc);
        Assert.Contains("<w:pageBreakBefore/>", doc);
        Assert.Contains("w:left=\"360\"", doc); // 18 pt indent
    }

    [Fact]
    public void WorkbookStoresNumbersAsNumbersAndUsesTheFont()
    {
        string path = _temp.Combine("x.xlsx");
        XlsxWriter.Write(path, [new XlsxWriter.Sheet("Trang 1", [["Tên", "Số lượng"], ["Bút", "1.250"], ["Mã", "0123"]], new HashSet<int> { 0 })], "Tahoma");
        string sheet = Entry(path, "xl/worksheets/sheet1.xml");
        System.Xml.Linq.XDocument.Parse(sheet);
        System.Xml.Linq.XDocument.Parse(Entry(path, "xl/workbook.xml"));
        Assert.Contains("<v>1250</v>", sheet);
        Assert.Contains(">0123<", sheet); // a code with a leading zero stays text
        Assert.Contains("s=\"1\"", sheet); // bold header
        Assert.Contains("Tahoma", Entry(path, "xl/styles.xml"));
        Assert.Equal("AA", XlsxWriter.ColumnName(26));
    }

    [Fact]
    public async Task PageEditorPlansArePutTogether()
    {
        string a = MakePdf("a.pdf", 3), b = MakePdf("b.pdf", 2);
        // B2, A1 turned, A3
        var plan = new PagePlan([new PlannedPage(1, 2), new PlannedPage(0, 1, 90), new PlannedPage(0, 3)]);
        string merged = (await Run("merge", [a, b], new ConvertOptions { Plan = plan })).Outputs[0];
        using (var doc = PdfReader.Open(merged, PdfDocumentOpenMode.Import))
        {
            Assert.Equal(3, doc.PageCount);
            Assert.Equal(90, doc.Pages[1].Rotate);
            Assert.Equal(0, doc.Pages[0].Rotate);
        }

        Assert.Contains("Trang 2", PdfText(merged, 0)); // page 2 of b first

        var all = new PagePlan([new(0, 1), new(0, 2), new(0, 3)], CutsAfter: new HashSet<int> { 1 });
        var split = await Run("split", [a], new ConvertOptions { Plan = all });
        Assert.Equal([2, 1], split.Outputs.Select(Pages));

        await Assert.ThrowsAsync<ConvertException>(() => Run("delete", [a], new ConvertOptions { Plan = new PagePlan([]) }));
        Assert.Equal(3, Pages(a));
    }

    [Fact]
    public void PlansGroupAndDescribePages()
    {
        var plan = new PagePlan([new(0, 1), new(0, 2), new(0, 3), new(0, 4)], new HashSet<int> { 0, 2 });
        Assert.Equal([1, 2, 1], plan.Groups().Select(g => g.Count));
        Assert.Equal(4, new PagePlan(plan.Pages).Groups().Count);
        Assert.Equal("1-3, 5, 7, 8", PagePlan.Describe([1, 2, 3, 5, 7, 8]));
        Assert.Equal(270, PlannedPage.Normalize(-90));
    }

    [Fact]
    public async Task ImagesToPdfFollowsTheEditorOrderAndTurns()
    {
        string wide = MakePng("wide.png", 400, 200), tall = MakePng("tall.png", 200, 400);
        var plan = new PagePlan([new PlannedPage(1, 1), new PlannedPage(0, 1, 90)]);
        string pdf = (await Run("img2pdf", [wide, tall], new ConvertOptions { Plan = plan })).Outputs[0];
        using var doc = PdfReader.Open(pdf, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
        // the wide image turned by 90° is now tall: portrait page
        Assert.True(doc.Pages[1].Height.Point > doc.Pages[1].Width.Point);
    }

    [Fact]
    public async Task PreviewWritesNothingUntilSaved()
    {
        string a = MakePdf("a.pdf", 2);
        string existing = _temp.File("a (đánh số).pdf", "already here");
        using var staging = new PreviewStaging();
        var result = await Run("pagenum", [a], new ConvertOptions { Staging = staging });
        Assert.StartsWith(staging.Root, result.Outputs[0]);
        Assert.Equal(["a.pdf", "a (đánh số).pdf"], Directory.GetFiles(_temp.Path).Select(Path.GetFileName).Order().Reverse());

        var saved = staging.Commit(result.Outputs);
        Assert.Single(saved);
        Assert.Equal(_temp.Path, Path.GetDirectoryName(saved[0]));
        Assert.NotEqual(existing, saved[0]); // free name, the existing file is kept
        Assert.Equal("already here", File.ReadAllText(existing));
        Assert.Equal(2, Pages(saved[0]));

        // A folder of outputs (split) is moved as a whole.
        using var staging2 = new PreviewStaging();
        var parts = await Run("split", [a], new ConvertOptions { Staging = staging2 });
        var moved = staging2.Commit(parts.Outputs);
        Assert.Equal(2, moved.Count);
        Assert.All(moved, p => Assert.True(File.Exists(p)));
        Assert.All(moved, p => Assert.StartsWith(_temp.Path, p));
    }

    [Fact]
    public async Task PdfTextBecomesWordWithItsFontAndExcelWithItsColumns()
    {
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        string path = _temp.Combine("bang.pdf");
        using (var doc = new PdfDocument())
        {
            var page = doc.AddPage();
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawString("BÁO CÁO DOANH THU", new XFont("Arial", 18, XFontStyleEx.Bold), XBrushes.Black, new XPoint(150, 70));
            var font = new XFont("Times New Roman", 12);
            string[][] rows = [["Tháng", "Số lượng", "Tiền"], ["Một", "12", "1.500.000"], ["Hai", "8", "980.000"]];
            for (int r = 0; r < rows.Length; r++)
            {
                for (int c = 0; c < rows[r].Length; c++)
                {
                    gfx.DrawString(rows[r][c], font, XBrushes.Black, new XPoint(72 + c * 170, 130 + r * 24));
                }
            }

            doc.Save(path);
        }

        var file = await Recognition.RecognizeAsync(path, new ConvertOptions(), null, CancellationToken.None);
        Assert.Equal("Times New Roman", file.Font);
        Assert.True(file.FontFound);
        var words = file.Pages[0].Words;
        Assert.Contains(words, w => w.Text == "DOANH" && w.Font == "Arial" && w.Bold && Math.Abs(w.Size - 18) < 0.6);

        var docx = ConvertEngine.SaveRecognized(ConvertTools.Find("ocr2word")!, file, new ConvertOptions(), null);
        string xml = Entry(docx.Outputs[0], "word/document.xml");
        Assert.Contains("BÁO CÁO DOANH THU", xml);
        Assert.Contains("w:ascii=\"Arial\"", xml);
        Assert.Contains("w:ascii=\"Times New Roman\"", xml);

        var sheets = ConvertEngine.Sheets(file);
        var table = sheets[0].Rows;
        int header = table.ToList().FindIndex(r => r.Contains("Tháng"));
        Assert.True(header >= 0);
        Assert.Equal(["Tháng", "Số lượng", "Tiền"], table[header].Where(c => c.Length > 0));
        int col = table[header].ToList().IndexOf("Tiền");
        Assert.Equal("1.500.000", table[header + 1][col]);
        var xlsx = ConvertEngine.SaveRecognized(ConvertTools.Find("ocr2excel")!, file, new ConvertOptions(), null);
        Assert.Contains("<v>1500000</v>", Entry(xlsx.Outputs[0], "xl/worksheets/sheet1.xml"));

        // Corrections made in the preview are what is written.
        var edited = ConvertEngine.SaveRecognized(ConvertTools.Find("ocr")!, file, new ConvertOptions(), new RecognizedEdit(Text: "đã sửa"));
        Assert.Equal("đã sửa", File.ReadAllText(edited.Outputs[0]));
    }

    [Fact]
    public void FontOfAPictureIsRecognizedOrFallsBackToTimesNewRoman()
    {
        foreach (string family in new[] { "Arial", "Times New Roman", "Courier New" })
        {
            var (gray, w, h, words) = Sta.Run(() => TextPicture(family, ["Chuyển", "đổi", "văn", "bản", "thành", "Word", "nhanh", "chóng", "chính", "xác"], 40));
            var result = FontMatcher.Analyze(gray, w, h, words);
            Assert.True(result.Detected, family);
            Assert.Equal(family, result.Family);
            Assert.InRange(result.EmPixels.Where(e => e > 0).Average(), 34, 46); // drawn at 40 px
        }

        // Noise is not a font: Times New Roman is used.
        var random = new Random(4);
        var noise = new byte[200 * 60];
        random.NextBytes(noise);
        var none = FontMatcher.Analyze(noise, 200, 60, [new FontMatcher.Word("Xin chào", new System.Windows.Rect(5, 5, 190, 50)), new FontMatcher.Word("bạn", new System.Windows.Rect(5, 5, 60, 50))]);
        Assert.False(none.Detected);
        Assert.Equal(TextLayout.FallbackFont, none.Family);
    }

    [Fact]
    public void PdfFontNamesMapToInstalledFonts()
    {
        Assert.Equal(("Times New Roman", true, false), InstalledFonts.FromPdfName("ABCDEF+TimesNewRomanPS-BoldMT"));
        Assert.Equal("Arial", InstalledFonts.FromPdfName("ArialMT").Family);
        Assert.Equal("Arial", InstalledFonts.FromPdfName("Helvetica-Oblique").Family);
        Assert.True(InstalledFonts.FromPdfName("Helvetica-Oblique").Italic);
        Assert.Null(InstalledFonts.FromPdfName("XYZQWE+NoSuchFontAnywhere").Family);
    }

    [Fact]
    public async Task OcrOfAPhotoGivesAnEditableWordDocument()
    {
        if (Ocr.CreateEngine() is null)
        {
            return; // this Windows has no OCR language
        }

        var (gray, w, h, _) = Sta.Run(() => TextPicture("Arial", ["Hello", "world", "from", "the", "scanner", "today"], 44));
        string png = SaveGray(gray, w, h, "scan.png");
        var file = await Recognition.RecognizeAsync(png, new ConvertOptions(), null, CancellationToken.None);
        string text = TextLayout.PlainText(file.Pages.Select(TextLayout.Paragraphs));
        Assert.Contains("scanner", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Arial", file.Font);
        var docx = ConvertEngine.SaveRecognized(ConvertTools.Find("ocr2word")!, file, new ConvertOptions(), null);
        Assert.Contains("Arial", Entry(docx.Outputs[0], "word/document.xml"));
    }

    [Fact]
    public async Task ScannedPdfPagesAreReadByOcr()
    {
        if (Ocr.CreateEngine() is null)
        {
            return; // this Windows has no OCR language
        }

        var (gray, w, h, _) = Sta.Run(() => TextPicture("Times New Roman", ["Quarterly", "report", "from", "the", "scanner", "department"], 48));
        string png = SaveGray(gray, w, h, "page.png");
        string pdf = (await Run("img2pdf", [png])).Outputs[0];
        using (var scan = UglyToad.PdfPig.PdfDocument.Open(pdf))
        {
            Assert.Empty(scan.GetPage(1).Letters); // a scan: no text layer
        }

        var file = await Recognition.RecognizeAsync(pdf, new ConvertOptions(), null, CancellationToken.None);
        string text = TextLayout.PlainText(file.Pages.Select(TextLayout.Paragraphs));
        Assert.Contains("Quarterly", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("department", text, StringComparison.OrdinalIgnoreCase);
        Assert.InRange(file.Pages[0].Width, 838, 846); // landscape A4 in points (a wide picture), from the PDF page
        var txt = await Run("pdf2txt", [pdf]);
        Assert.Contains("scanner", File.ReadAllText(txt.Outputs[0]), StringComparison.OrdinalIgnoreCase);
    }

    private static string Entry(string zipPath, string name)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static string PdfText(string path, int page)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(path);
        return doc.GetPage(page + 1).Text;
    }

    /// <summary>Black words on white, two lines, as a grey picture with each word's box.</summary>
    private static (byte[] Gray, int W, int H, List<FontMatcher.Word> Words) TextPicture(string family, string[] text, double em)
    {
        int w = 1400, h = (int)(em * 4);
        var visual = new DrawingVisual();
        var words = new List<FontMatcher.Word>();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, w, h));
            double x = 20, y = em * 0.5;
            var typeface = new Typeface(family);
            foreach (string word in text)
            {
                var formatted = new FormattedText(word, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight, typeface, em, Brushes.Black, 1.0);
                if (x + formatted.Width > w - 20)
                {
                    x = 20;
                    y += em * 1.6;
                }

                dc.DrawText(formatted, new System.Windows.Point(x, y));
                var ink = formatted.BuildGeometry(new System.Windows.Point(x, y)).Bounds;
                words.Add(new FontMatcher.Word(word, ink));
                x += formatted.Width + em * 0.35;
            }
        }

        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bgra = new byte[w * h * 4];
        bitmap.CopyPixels(bgra, w * 4, 0);
        var gray = new byte[w * h];
        for (int i = 0; i < gray.Length; i++)
        {
            gray[i] = (byte)((bgra[i * 4] + bgra[i * 4 + 1] + bgra[i * 4 + 2]) / 3);
        }

        return (gray, w, h, words);
    }

    private string SaveGray(byte[] gray, int w, int h, string name)
    {
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, gray, w);
        string path = _temp.Combine(name);
        using var file = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(file);
        return path;
    }

    private Task<ConvertResult> Run(string tool, IReadOnlyList<string> files, ConvertOptions? options = null) =>
        ConvertEngine.RunAsync(ConvertTools.Find(tool)!, files, options ?? new ConvertOptions(), null, CancellationToken.None);

    private static int Pages(string path)
    {
        using var doc = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    private string MakePdf(string name, int pages)
    {
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        using var doc = new PdfDocument();
        for (int i = 1; i <= pages; i++)
        {
            var page = doc.AddPage();
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawString($"Trang {i}", new XFont("Arial", 20), XBrushes.Black, new XPoint(50, 80));
        }

        string path = _temp.Combine(name);
        doc.Save(path);
        return path;
    }

    private string MakePng(string name, int w, int h)
    {
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 200;
            pixels[i + 3] = (byte)(i % 255);
        }

        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        string path = _temp.Combine(name);
        using var file = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(file);
        return path;
    }

    private static BitmapFrame Decode(string path)
    {
        using var stream = File.OpenRead(path);
        return BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
    }
}
