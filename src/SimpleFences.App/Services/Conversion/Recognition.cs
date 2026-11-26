using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using SimpleFences.Core.Conversion;
using WinGraphics = Windows.Graphics.Imaging;
using WinOcr = Windows.Media.Ocr;
using WinPdf = Windows.Data.Pdf;
using WinStreams = Windows.Storage.Streams;

namespace SimpleFences.App.Services.Conversion;

/// <summary>
/// The text of one file as positioned words, ready to become a Word document, a workbook or plain text.
/// <see cref="Font"/> is the main font; <see cref="FontFound"/> is false when it could not be told (then it is
/// <see cref="TextLayout.FallbackFont"/>).
/// </summary>
public sealed record RecognizedFile(string Path, IReadOnlyList<TextPage> Pages, string Font, bool FontFound, string? Note)
{
    public bool IsEmpty => Pages.All(p => p.Words.Count == 0);
}

/// <summary>
/// Reads text with its look: PDF pages that contain text give exact words, fonts and sizes; images and scanned pages
/// are read by the OCR built into Windows and their font is matched by <see cref="FontMatcher"/>.
/// </summary>
internal static class Recognition
{
    /// <summary>Longest side of a scanned PDF page rendered for OCR (about 300 dpi for A4).</summary>
    private const double OcrRenderMax = 3000;

    /// <summary>A page with fewer letters than this is treated as a scan.</summary>
    private const int MinLetters = 8;

    public static async Task<RecognizedFile> RecognizeAsync(string input, ConvertOptions o, IProgress<string>? progress, CancellationToken cancel)
    {
        WinOcr.OcrEngine? engine = null;
        WinOcr.OcrEngine Engine() => engine ??= Ocr.CreateEngine() ?? throw new ConvertException(Localization.Loc.T("Convert_NoOcr"));
        var pages = new List<TextPage>();
        var fonts = new List<(string Font, bool Found, int Chars)>();
        bool usedOcr = false;

        if (Path.GetExtension(input).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            var layer = await Task.Run(() => ReadTextLayer(input, o), cancel);
            WinPdf.PdfDocument? windowsPdf = null;
            for (int i = 0; i < layer.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress?.Report(Localization.Loc.F("Convert_ReadingPage", i + 1, layer.Count));
                if (layer[i] is { } textPage)
                {
                    pages.Add(textPage.Page);
                    fonts.AddRange(textPage.Fonts);
                    continue;
                }

                windowsPdf ??= await ConvertEngine.LoadWindowsPdfAsync(input, o);
                using var pdfPage = windowsPdf.GetPage((uint)i);
                using var stream = new WinStreams.InMemoryRandomAccessStream();
                double scale = Math.Min(4.0, OcrRenderMax / Math.Max(pdfPage.Size.Width, pdfPage.Size.Height));
                await pdfPage.RenderToStreamAsync(stream, new WinPdf.PdfPageRenderOptions { DestinationWidth = (uint)(pdfPage.Size.Width * scale) });
                // Page size in points (Windows gives it in 1/96 inch).
                var scanned = await OcrPageAsync(Engine(), stream, Path.GetFileName(input), pdfPage.Size.Width * 0.75, pdfPage.Size.Height * 0.75, cancel);
                pages.Add(scanned.Page);
                fonts.Add(scanned.Font);
                usedOcr = true;
            }
        }
        else
        {
            progress?.Report(Path.GetFileName(input));
            using var stream = File.OpenRead(input).AsRandomAccessStream();
            var scanned = await OcrPageAsync(Engine(), stream, Path.GetFileName(input), null, null, cancel);
            pages.Add(scanned.Page);
            fonts.Add(scanned.Font);
            usedOcr = true;
        }

        var main = fonts.Where(f => f.Chars > 0).GroupBy(f => f.Font).OrderByDescending(g => g.Sum(f => f.Chars)).FirstOrDefault();
        string font = main?.Key ?? TextLayout.FallbackFont;
        bool found = main is not null && main.Any(f => f.Found);
        return new RecognizedFile(input, pages, font, found, usedOcr && engine is not null ? Ocr.LanguageNote(engine) : null);
    }

    // ---- PDF text layer -----------------------------------------------------------------------------------------

    private sealed record LayerPage(TextPage Page, List<(string Font, bool Found, int Chars)> Fonts);

    /// <summary>One entry per page: the words of the text layer, or null for a page without text (a scan).</summary>
    private static List<LayerPage?> ReadTextLayer(string input, ConvertOptions o)
    {
        try
        {
            using var doc = string.IsNullOrEmpty(o.Password)
                ? UglyToad.PdfPig.PdfDocument.Open(input)
                : UglyToad.PdfPig.PdfDocument.Open(input, new UglyToad.PdfPig.ParsingOptions { Password = o.Password });
            var result = new List<LayerPage?>();
            foreach (var page in doc.GetPages())
            {
                if (page.Letters.Count(l => !string.IsNullOrWhiteSpace(l.Value)) < MinLetters)
                {
                    result.Add(null);
                    continue;
                }

                var words = new List<TextWord>();
                var fonts = new List<(string, bool, int)>();
                foreach (var word in page.GetWords())
                {
                    if (string.IsNullOrWhiteSpace(word.Text) || word.Letters.Count == 0)
                    {
                        continue;
                    }

                    var letter = word.Letters[word.Letters.Count / 2];
                    var (family, boldName, italicName) = InstalledFonts.FromPdfName(letter.FontName);
                    bool bold = boldName || letter.FontDetails?.IsBold == true;
                    bool italic = italicName || letter.FontDetails?.IsItalic == true;
                    double size = word.Letters.Select(l => l.PointSize).OrderBy(s => s).ElementAt(word.Letters.Count / 2);
                    if (size <= 0)
                    {
                        size = word.BoundingBox.Height;
                    }

                    var box = word.BoundingBox;
                    words.Add(new TextWord(word.Text, box.Left, page.Height - box.Top, box.Width, Math.Max(0.5, box.Height),
                        family ?? TextLayout.FallbackFont, size, bold, italic));
                    fonts.Add((family ?? TextLayout.FallbackFont, family is not null, word.Text.Length));
                }

                result.Add(new LayerPage(new TextPage(page.Width, page.Height, words), fonts));
            }

            return result;
        }
        catch (Exception ex) when (ex is not ConvertException && ex.GetType().Name.Contains("Password", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConvertException(Localization.Loc.T(string.IsNullOrEmpty(o.Password) ? "Convert_NeedsPassword" : "Convert_WrongPassword"));
        }
        catch (Exception ex) when (ex is not ConvertException and not OperationCanceledException)
        {
            Core.Diagnostics.Log.Warn("PdfPig could not read the PDF text.", ex);
            throw new ConvertException(Localization.Loc.F("Convert_PdfUnreadable", Path.GetFileName(input)));
        }
    }

    // ---- OCR ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Reads a picture. <paramref name="pageWidth"/>/<paramref name="pageHeight"/> (points) are known for PDF pages; for a
    /// photo the picture's dpi is used when it has a real one (scanners), else the picture is taken as an A4 page wide.
    /// </summary>
    private static async Task<(TextPage Page, (string Font, bool Found, int Chars) Font)> OcrPageAsync(
        WinOcr.OcrEngine engine, WinStreams.IRandomAccessStream stream, string name, double? pageWidth, double? pageHeight, CancellationToken cancel)
    {
        stream.Seek(0);
        WinGraphics.BitmapDecoder decoder;
        try
        {
            decoder = await WinGraphics.BitmapDecoder.CreateAsync(stream);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Core.Diagnostics.Log.Warn("Windows could not decode a picture for OCR.", ex);
            throw new ConvertException(Localization.Loc.F("Convert_ImageUnsupported", name));
        }

        uint max = WinOcr.OcrEngine.MaxImageDimension;
        double fit = Math.Min(1.0, (double)max / Math.Max(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight));
        var transform = new WinGraphics.BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * fit),
            ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * fit),
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            WinGraphics.BitmapPixelFormat.Bgra8, WinGraphics.BitmapAlphaMode.Premultiplied, transform,
            WinGraphics.ExifOrientationMode.RespectExifOrientation, WinGraphics.ColorManagementMode.DoNotColorManage);
        cancel.ThrowIfCancellationRequested();
        var result = await engine.RecognizeAsync(bitmap);
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;

        // Points per pixel.
        double scale, width, height;
        bool guessedSize = false;
        if (pageWidth is { } pw && pageHeight is { } ph)
        {
            scale = pw / w;
            width = pw;
            height = ph;
        }
        else if (decoder.DpiX is >= 100 and <= 1200)
        {
            scale = 72.0 / (decoder.DpiX * fit);
            width = w * scale;
            height = h * scale;
        }
        else
        {
            width = w > h ? 841.9 : 595.3; // A4
            scale = width / w;
            height = Math.Max(w > h ? 595.3 : 841.9, h * scale);
            guessedSize = true;
        }

        var ocrWords = result.Lines.SelectMany(l => l.Words).Where(x => !string.IsNullOrWhiteSpace(x.Text)).ToList();
        if (ocrWords.Count == 0)
        {
            return (new TextPage(width, height, []), (TextLayout.FallbackFont, false, 0));
        }

        var buffer = new WinStreams.Buffer((uint)(w * h * 4));
        bitmap.CopyToBuffer(buffer);
        byte[] bgra = buffer.ToArray();
        var gray = new byte[w * h];
        for (int i = 0, p = 0; i < gray.Length; i++, p += 4)
        {
            // Premultiplied: transparent areas count as white paper.
            int a = bgra[p + 3];
            int lum = (bgra[p] * 29 + bgra[p + 1] * 150 + bgra[p + 2] * 77) >> 8;
            gray[i] = (byte)(lum + (255 - a));
        }

        var boxes = ocrWords.Select(x => new FontMatcher.Word(x.Text, new Rect(x.BoundingRect.X, x.BoundingRect.Y, x.BoundingRect.Width, x.BoundingRect.Height))).ToList();
        var fonts = await Task.Run(() => FontMatcher.Analyze(gray, w, h, boxes), cancel);
        var words = new List<TextWord>(ocrWords.Count);
        for (int i = 0; i < ocrWords.Count; i++)
        {
            var r = boxes[i].Box;
            double em = fonts.EmPixels[i] > 0 ? fonts.EmPixels[i] : r.Height / 0.9;
            words.Add(new TextWord(ocrWords[i].Text, r.X * scale, r.Y * scale, r.Width * scale, r.Height * scale, fonts.Family, em * scale, fonts.Bold[i]));
        }

        var page = TextLayout.Smooth(new TextPage(width, height, words), guessedSize);
        return (page, (fonts.Family, fonts.Detected, words.Sum(x => x.Text.Length)));
    }
}

/// <summary>Text recognition built into Windows (no download, nothing leaves the PC).</summary>
internal static class Ocr
{
    /// <summary>Vietnamese when its OCR pack is installed, else the user's languages, else English.</summary>
    public static WinOcr.OcrEngine? CreateEngine()
    {
        foreach (string tag in new[] { "vi", "vi-VN" })
        {
            var language = new Windows.Globalization.Language(tag);
            if (WinOcr.OcrEngine.IsLanguageSupported(language))
            {
                return WinOcr.OcrEngine.TryCreateFromLanguage(language);
            }
        }

        return WinOcr.OcrEngine.TryCreateFromUserProfileLanguages()
            ?? WinOcr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
    }

    public static string? LanguageNote(WinOcr.OcrEngine engine) =>
        engine.RecognizerLanguage.LanguageTag.StartsWith("vi", StringComparison.OrdinalIgnoreCase)
            ? null
            : Localization.Loc.T("Convert_OcrNoVietnamese");
}
