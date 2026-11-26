using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SimpleFences.Core.Conversion;
using SimpleFences.Core.FileOps;
using WinGraphics = Windows.Graphics.Imaging;
using WinPdf = Windows.Data.Pdf;
using WinStorage = Windows.Storage;
using WinStreams = Windows.Storage.Streams;

namespace SimpleFences.App.Services.Conversion;

/// <summary>Options typed in the converter (only the ones a tool shows are used).</summary>
public sealed record ConvertOptions
{
    public string? Pages { get; init; }

    public int Angle { get; init; } = 90;

    public string? Text { get; init; }

    public string? Password { get; init; }

    /// <summary>"jpg", "png", "bmp", "tiff" or "gif".</summary>
    public string ImageFormat { get; init; } = "jpg";

    /// <summary>JPEG quality 10–100.</summary>
    public int Quality { get; init; } = 85;

    public int Dpi { get; init; } = 150;

    /// <summary>Longest side in pixels for "resize images".</summary>
    public int MaxSize { get; init; } = 1600;

    /// <summary>Null = next to the (first) input file.</summary>
    public string? OutputFolder { get; init; }

    /// <summary>Pages as arranged in the page editor (order, rotation, cuts). Replaces <see cref="Pages"/> for the organize tools and "images to PDF".</summary>
    public PagePlan? Plan { get; init; }

    /// <summary>For a preview: outputs are written here first and only moved next to the inputs when the user keeps them.</summary>
    public PreviewStaging? Staging { get; init; }
}

/// <summary>A user-facing problem (bad page list, wrong password, Office missing…): shown as is, not logged as a bug.</summary>
public sealed class ConvertException(string message) : Exception(message);

/// <summary>Result of one run: the files written (never overwriting anything) and an optional note for the user.</summary>
public sealed record ConvertResult(IReadOnlyList<string> Outputs, string? Note = null);

/// <summary>
/// The conversions. Input files are only read; every output gets a free name ("Tên (2).pdf") so nothing is overwritten.
/// PDF editing uses PDFsharp (MIT), text extraction PdfPig (Apache 2.0), page rendering and OCR are built into Windows,
/// Office files are converted by Microsoft Office or LibreOffice when one of them is installed.
/// </summary>
public static class ConvertEngine
{
    private static int s_fontsReady;

    public static async Task<ConvertResult> RunAsync(ConvertTool tool, IReadOnlyList<string> inputs, ConvertOptions options, IProgress<string>? progress, CancellationToken cancel)
    {
        if (Interlocked.Exchange(ref s_fontsReady, 1) == 0)
        {
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }

        if (inputs.Count == 0)
        {
            throw new ConvertException(T("Convert_NoFiles"));
        }

        if (options.Plan is { } plan && tool.Id is "merge" or "split" or "extract" or "delete" or "reorder" or "rotate")
        {
            return await Task.Run(() => Compose(tool.Id, inputs, options, plan), cancel);
        }

        if (tool.Combines)
        {
            return tool.Id switch
            {
                "merge" => await Task.Run(() => Merge(inputs, options), cancel),
                _ => await Task.Run(() => ImagesToPdf(inputs, options, cancel), cancel),
            };
        }

        var outputs = new List<string>();
        var notes = new List<string>();
        for (int i = 0; i < inputs.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            string input = inputs[i];
            progress?.Report(inputs.Count > 1 ? $"{i + 1}/{inputs.Count} · {Path.GetFileName(input)}" : Path.GetFileName(input));
            var result = await RunOneAsync(tool, input, options, progress, cancel);
            outputs.AddRange(result.Outputs);
            if (result.Note is { } note && !notes.Contains(note))
            {
                notes.Add(note);
            }
        }

        return new ConvertResult(outputs, notes.Count > 0 ? string.Join("\n", notes) : null);
    }

    private static Task<ConvertResult> RunOneAsync(ConvertTool tool, string input, ConvertOptions o, IProgress<string>? progress, CancellationToken cancel) => tool.Id switch
    {
        "split" => Task.Run(() => Split(input, o), cancel),
        "extract" => Task.Run(() => Pick(input, o, PageRanges.Parse(o.Pages, PageCount(input, o)), T("Convert_SuffixExtract")), cancel),
        "delete" => Task.Run(() => DeletePages(input, o), cancel),
        "reorder" => Task.Run(() => Pick(input, o, PageRanges.Parse(o.Pages, PageCount(input, o)), T("Convert_SuffixReorder")), cancel),
        "rotate" => Task.Run(() => Rotate(input, o), cancel),
        "pdf2word" when Office.Available("Word.Application") => RunStaAsync(() => PdfToWord(input, o)),
        "pdf2word" or "ocr2word" or "ocr2excel" or "ocr" or "pdf2txt" => RecognizeAndSaveAsync(tool, input, o, progress, cancel),
        "pdf2jpg" => PdfToImagesAsync(input, o, jpeg: true, cancel),
        "pdf2png" => PdfToImagesAsync(input, o, jpeg: false, cancel),
        "pdfimages" => Task.Run(() => ExtractImages(input, o), cancel),
        "word2pdf" or "excel2pdf" or "ppt2pdf" => RunStaAsync(() => OfficeToPdf(input, o, tool.Id)),
        "txt2pdf" => Task.Run(() => TextToPdf(input, o), cancel),
        "pagenum" => Task.Run(() => PageNumbers(input, o), cancel),
        "watermark" => Task.Run(() => Watermark(input, o), cancel),
        "compress" => Task.Run(() => Compress(input, o), cancel),
        "protect" => Task.Run(() => Protect(input, o), cancel),
        "unlock" => Task.Run(() => Unlock(input, o), cancel),
        "imgconvert" => Task.Run(() => ConvertImage(input, o, o.ImageFormat, resize: false), cancel),
        "imgresize" => Task.Run(() => ConvertImage(input, o, SameFormat(input), resize: true), cancel),
        "imgcompress" => Task.Run(() => ConvertImage(input, o, "jpg", resize: false), cancel),
        _ => throw new ConvertException("Unknown tool " + tool.Id),
    };

    // ---- Organize -------------------------------------------------------------------------------------------

    private static ConvertResult Merge(IReadOnlyList<string> inputs, ConvertOptions o)
    {
        using var output = new PdfDocument();
        foreach (string input in inputs)
        {
            using var source = OpenPdf(input, PdfDocumentOpenMode.Import, o);
            foreach (var page in source.Pages)
            {
                output.AddPage(page);
            }
        }

        return new([Save(output, Out(inputs[0], o, T("Convert_SuffixMerge"), ".pdf"))]);
    }

    private static ConvertResult Split(string input, ConvertOptions o)
    {
        using var source = OpenPdf(input, PdfDocumentOpenMode.Import, o);
        int count = source.PageCount;
        var groups = string.IsNullOrWhiteSpace(o.Pages)
            ? Enumerable.Range(1, count).Select(p => (IReadOnlyList<int>)[p]).ToList()
            : PageRanges.ParseGroups(o.Pages, count);
        string folder = OutFolder(input, o, T("Convert_SuffixSplit"));
        var outputs = new List<string>();
        foreach (var group in groups)
        {
            using var part = new PdfDocument();
            foreach (int p in group)
            {
                part.AddPage(source.Pages[p - 1]);
            }

            string label = group.Count == 1 ? $"{group[0]}" : $"{group[0]}-{group[^1]}";
            outputs.Add(Save(part, NameCollision.GetAvailablePath(folder, $"{Path.GetFileNameWithoutExtension(input)} - {T("Convert_Page")} {label}.pdf", false)));
        }

        return new(outputs);
    }

    private static ConvertResult Pick(string input, ConvertOptions o, IReadOnlyList<int> pages, string suffix)
    {
        using var source = OpenPdf(input, PdfDocumentOpenMode.Import, o);
        using var output = new PdfDocument();
        foreach (int p in pages)
        {
            output.AddPage(source.Pages[p - 1]);
        }

        return new([Save(output, Out(input, o, suffix, ".pdf"))]);
    }

    private static ConvertResult DeletePages(string input, ConvertOptions o)
    {
        int count = PageCount(input, o);
        var keep = PageRanges.Complement(o.Pages, count);
        if (keep.Count == 0)
        {
            throw new ConvertException(T("Convert_DeleteAll"));
        }

        return Pick(input, o, keep, T("Convert_SuffixDelete"));
    }

    private static ConvertResult Rotate(string input, ConvertOptions o)
    {
        using var doc = OpenPdf(input, PdfDocumentOpenMode.Modify, o);
        foreach (int p in PageRanges.Parse(o.Pages, doc.PageCount).Distinct())
        {
            var page = doc.Pages[p - 1];
            page.Rotate = ((page.Rotate + o.Angle) % 360 + 360) % 360;
        }

        return new([Save(doc, Out(input, o, T("Convert_SuffixRotate"), ".pdf"))]);
    }

    /// <summary>The pages the user arranged in the page editor, in that order and rotation (split: one file per group).</summary>
    private static ConvertResult Compose(string toolId, IReadOnlyList<string> inputs, ConvertOptions o, PagePlan plan)
    {
        if (plan.Pages.Count == 0)
        {
            throw new ConvertException(T(toolId == "delete" ? "Convert_DeleteAll" : "Convert_NoPages"));
        }

        var sources = new Dictionary<int, PdfDocument>();
        try
        {
            PdfDocument Source(int file) => sources.TryGetValue(file, out var doc) ? doc : sources[file] = OpenPdf(inputs[file], PdfDocumentOpenMode.Import, o);

            if (toolId == "split")
            {
                string folder = OutFolder(inputs[0], o, T("Convert_SuffixSplit"));
                var outputs = new List<string>();
                var groups = plan.Groups();
                for (int g = 0; g < groups.Count; g++)
                {
                    using var part = new PdfDocument();
                    foreach (var page in groups[g])
                    {
                        AddPlanned(part, Source(page.File), page);
                    }

                    var numbers = groups[g].Select(p => p.Page).ToList();
                    bool consecutive = numbers.Zip(numbers.Skip(1)).All(x => x.Second == x.First + 1);
                    string label = numbers.Count == 1 ? $"{T("Convert_Page")} {numbers[0]}"
                        : consecutive ? $"{T("Convert_Page")} {numbers[0]}-{numbers[^1]}"
                        : $"{T("Convert_Part")} {g + 1}";
                    outputs.Add(Save(part, NameCollision.GetAvailablePath(folder, $"{Path.GetFileNameWithoutExtension(inputs[0])} - {label}.pdf", false)));
                }

                return new(outputs);
            }

            using var output = new PdfDocument();
            foreach (var page in plan.Pages)
            {
                AddPlanned(output, Source(page.File), page);
            }

            string suffix = toolId switch
            {
                "merge" => T("Convert_SuffixMerge"),
                "extract" => T("Convert_SuffixExtract"),
                "delete" => T("Convert_SuffixDelete"),
                "reorder" => T("Convert_SuffixReorder"),
                _ => T("Convert_SuffixRotate"),
            };
            return new([Save(output, Out(inputs[0], o, suffix, ".pdf"))]);
        }
        finally
        {
            foreach (var doc in sources.Values)
            {
                doc.Dispose();
            }
        }
    }

    private static void AddPlanned(PdfDocument output, PdfDocument source, PlannedPage planned)
    {
        if (planned.Page < 1 || planned.Page > source.PageCount)
        {
            throw new FormatException("Page out of range.");
        }

        var page = output.AddPage(source.Pages[planned.Page - 1]);
        if (PlannedPage.Normalize(planned.Rotation) != 0)
        {
            page.Rotate = PlannedPage.Normalize(page.Rotate + planned.Rotation);
        }
    }

    // ---- Edit -------------------------------------------------------------------------------------------------

    private static ConvertResult PageNumbers(string input, ConvertOptions o)
    {
        using var doc = OpenPdf(input, PdfDocumentOpenMode.Modify, o);
        var font = new XFont("Arial", 10);
        for (int i = 0; i < doc.PageCount; i++)
        {
            var page = doc.Pages[i];
            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double w = gfx.PageSize.Width, h = gfx.PageSize.Height;
            gfx.DrawString($"{i + 1} / {doc.PageCount}", font, XBrushes.DimGray, new XRect(0, h - 28, w, 16), XStringFormats.Center);
        }

        return new([Save(doc, Out(input, o, T("Convert_SuffixNumbers"), ".pdf"))]);
    }

    private static ConvertResult Watermark(string input, ConvertOptions o)
    {
        string text = (o.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            throw new ConvertException(T("Convert_NeedText"));
        }

        using var doc = OpenPdf(input, PdfDocumentOpenMode.Modify, o);
        var brush = new XSolidBrush(XColor.FromArgb(60, 200, 30, 30));
        foreach (var page in doc.Pages)
        {
            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            double w = gfx.PageSize.Width, h = gfx.PageSize.Height;
            double size = Math.Clamp(Math.Sqrt(w * w + h * h) / Math.Max(4, text.Length) * 1.2, 18, 96);
            var font = new XFont("Arial", size, XFontStyleEx.Bold);
            gfx.TranslateTransform(w / 2, h / 2);
            gfx.RotateTransform(-Math.Atan2(h, w) * 180 / Math.PI);
            gfx.DrawString(text, font, brush, new XRect(-w, -size, 2 * w, 2 * size), XStringFormats.Center);
        }

        return new([Save(doc, Out(input, o, T("Convert_SuffixWatermark"), ".pdf"))]);
    }

    private static ConvertResult Compress(string input, ConvertOptions o)
    {
        long before = new FileInfo(input).Length;
        using var doc = OpenPdf(input, PdfDocumentOpenMode.Modify, o);
        doc.Options.NoCompression = false;
        doc.Options.CompressContentStreams = true;
        doc.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
        doc.Options.UseFlateDecoderForJpegImages = PdfUseFlateDecoderForJpegImages.Automatic;
        doc.Options.EnableCcittCompressionForBilevelImages = true;
        string output = Save(doc, Out(input, o, T("Convert_SuffixCompress"), ".pdf"));
        long after = new FileInfo(output).Length;
        if (after >= before)
        {
            File.Delete(output);
            throw new ConvertException(T("Convert_CompressNoGain"));
        }

        return new([output], string.Format(Localization.Loc.Culture, T("Convert_CompressResult"), Size(before), Size(after), 100 - after * 100 / before));
    }

    // ---- Security ---------------------------------------------------------------------------------------------

    private static ConvertResult Protect(string input, ConvertOptions o)
    {
        if (string.IsNullOrEmpty(o.Password))
        {
            throw new ConvertException(T("Convert_NeedPassword"));
        }

        using var doc = OpenPdf(input, PdfDocumentOpenMode.Modify, o with { Password = null });
        doc.SecuritySettings.UserPassword = o.Password;
        doc.SecuritySettings.OwnerPassword = o.Password;
        return new([Save(doc, Out(input, o, T("Convert_SuffixProtect"), ".pdf"))]);
    }

    private static ConvertResult Unlock(string input, ConvertOptions o)
    {
        using var doc = OpenPdf(input, PdfDocumentOpenMode.Modify, o);
        doc.SecurityHandler.SetEncryptionToNoneAndResetPasswords();
        return new([Save(doc, Out(input, o, T("Convert_SuffixUnlock"), ".pdf"))]);
    }

    // ---- From PDF -----------------------------------------------------------------------------------------------

    private static async Task<ConvertResult> PdfToImagesAsync(string input, ConvertOptions o, bool jpeg, CancellationToken cancel)
    {
        var pdf = await LoadWindowsPdfAsync(input, o);
        var pages = PageRanges.Parse(o.Pages, (int)pdf.PageCount).Distinct().ToList();
        string folder = OutFolder(input, o, T("Convert_SuffixImages"));
        string name = Path.GetFileNameWithoutExtension(input);
        var outputs = new List<string>();
        foreach (int p in pages)
        {
            cancel.ThrowIfCancellationRequested();
            using var page = pdf.GetPage((uint)(p - 1));
            string path = NameCollision.GetAvailablePath(folder, $"{name} - {T("Convert_Page")} {p}{(jpeg ? ".jpg" : ".png")}", false);
            using var stream = new WinStreams.InMemoryRandomAccessStream();
            var options = new WinPdf.PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(1, page.Size.Width * Math.Clamp(o.Dpi, 50, 600) / 96.0),
                BitmapEncoderId = jpeg ? WinGraphics.BitmapEncoder.JpegEncoderId : WinGraphics.BitmapEncoder.PngEncoderId,
            };
            await page.RenderToStreamAsync(stream, options);
            stream.Seek(0);
            await using (var file = File.Create(path))
            {
                await stream.AsStreamForRead().CopyToAsync(file, cancel);
            }

            outputs.Add(path);
        }

        return new(outputs);
    }

    private static ConvertResult ExtractImages(string input, ConvertOptions o)
    {
        string folder = OutFolder(input, o, T("Convert_SuffixImages"));
        string name = Path.GetFileNameWithoutExtension(input);
        var outputs = new List<string>();
        using (var doc = string.IsNullOrEmpty(o.Password)
                   ? UglyToad.PdfPig.PdfDocument.Open(input)
                   : UglyToad.PdfPig.PdfDocument.Open(input, new UglyToad.PdfPig.ParsingOptions { Password = o.Password }))
        {
            foreach (var page in doc.GetPages())
            {
                int n = 0;
                foreach (var image in page.GetImages())
                {
                    n++;
                    byte[] bytes;
                    string ext;
                    if (image.TryGetPng(out var png))
                    {
                        bytes = png;
                        ext = ".png";
                    }
                    else if (image.RawBytes.ToArray() is { Length: > 2 } raw && raw[0] == 0xFF && raw[1] == 0xD8)
                    {
                        bytes = raw;
                        ext = ".jpg";
                    }
                    else
                    {
                        continue; // a format Windows could not open anyway
                    }

                    string path = NameCollision.GetAvailablePath(folder, $"{name} - {T("Convert_Page")} {page.Number} - {n}{ext}", false);
                    File.WriteAllBytes(path, bytes);
                    outputs.Add(path);
                }
            }
        }

        if (outputs.Count == 0)
        {
            TryRemoveEmptyFolder(folder);
            throw new ConvertException(T("Convert_NoImages"));
        }

        return new(outputs);
    }

    /// <summary>Word rebuilds the layout (images, tables); if Word fails, the text is rebuilt with its fonts instead.</summary>
    private static ConvertResult PdfToWord(string input, ConvertOptions o)
    {
        string output = Out(input, o, string.Empty, ".docx");
        try
        {
            Office.Run("Word.Application", app =>
            {
                app.DisplayAlerts = 0;
                dynamic doc = app.Documents.Open(input, false, true, false, o.Password ?? string.Empty);
                try
                {
                    doc.SaveAs2(output, 16); // wdFormatXMLDocument
                }
                finally
                {
                    doc.Close(false);
                }
            });
            if (File.Exists(output))
            {
                return new([output]);
            }
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
            Core.Diagnostics.Log.Warn("Word could not convert the PDF; rebuilding the text instead.", ex);
        }

        TryDelete(output);
        var file = Recognition.RecognizeAsync(input, o, null, CancellationToken.None).GetAwaiter().GetResult();
        return SaveRecognized(ConvertTools.Find("pdf2word")!, file, o, edited: null);
    }

    // ---- To PDF -------------------------------------------------------------------------------------------------

    private static ConvertResult ImagesToPdf(IReadOnlyList<string> inputs, ConvertOptions o, CancellationToken cancel)
    {
        using var doc = new PdfDocument();
        var plan = o.Plan?.Pages ?? inputs.Select((_, i) => new PlannedPage(i, 1)).ToList();
        if (plan.Count == 0)
        {
            throw new ConvertException(T("Convert_NoPages"));
        }

        foreach (var planned in plan)
        {
            cancel.ThrowIfCancellationRequested();
            BitmapSource bitmap = LoadImage(inputs[planned.File]);
            if (PlannedPage.Normalize(planned.Rotation) is int turn and not 0)
            {
                bitmap = new TransformedBitmap(bitmap, new RotateTransform(turn));
                bitmap.Freeze();
            }

            bool hasAlpha = bitmap.Format.Masks.Count == 4 || bitmap.Format == PixelFormats.Bgra32 || bitmap.Format == PixelFormats.Pbgra32;
            using var ms = new MemoryStream();
            BitmapEncoder encoder = hasAlpha ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 92 };
            encoder.Frames.Add(BitmapFrame.Create(hasAlpha ? bitmap : ToBgr(bitmap)));
            encoder.Save(ms);
            ms.Position = 0;
            using var image = XImage.FromStream(ms);
            var page = doc.AddPage();
            bool landscape = bitmap.PixelWidth > bitmap.PixelHeight;
            page.Size = PdfSharp.PageSize.A4;
            page.Orientation = landscape ? PdfSharp.PageOrientation.Landscape : PdfSharp.PageOrientation.Portrait;
            using var gfx = XGraphics.FromPdfPage(page);
            double margin = 18, pw = gfx.PageSize.Width - 2 * margin, ph = gfx.PageSize.Height - 2 * margin;
            double scale = Math.Min(pw / bitmap.PixelWidth, ph / bitmap.PixelHeight);
            double w = bitmap.PixelWidth * scale, h = bitmap.PixelHeight * scale;
            gfx.DrawImage(image, margin + (pw - w) / 2, margin + (ph - h) / 2, w, h);
        }

        return new([Save(doc, Out(inputs[0], o, inputs.Count > 1 ? T("Convert_SuffixMerge") : string.Empty, ".pdf"))]);
    }

    private static ConvertResult TextToPdf(string input, ConvertOptions o)
    {
        string text = File.ReadAllText(input).Replace("\r\n", "\n").Replace('\t', ' ');
        using var doc = new PdfDocument();
        var font = new XFont("Arial", 10.5);
        const double margin = 50;
        PdfPage? page = null;
        XGraphics? gfx = null;
        double y = 0, lineHeight = 0, width = 0, bottom = 0;

        void NewPage()
        {
            gfx?.Dispose();
            page = doc.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            gfx = XGraphics.FromPdfPage(page);
            lineHeight = font.GetHeight() * 1.25;
            width = gfx.PageSize.Width - 2 * margin;
            bottom = gfx.PageSize.Height - margin;
            y = margin;
        }

        NewPage();
        foreach (string paragraph in text.Split('\n'))
        {
            foreach (string line in Wrap(gfx!, paragraph, font, width))
            {
                if (y + lineHeight > bottom)
                {
                    NewPage();
                }

                gfx!.DrawString(line, font, XBrushes.Black, new XRect(margin, y, width, lineHeight), XStringFormats.TopLeft);
                y += lineHeight;
            }
        }

        gfx?.Dispose();
        return new([Save(doc, Out(input, o, string.Empty, ".pdf"))]);
    }

    private static IEnumerable<string> Wrap(XGraphics gfx, string paragraph, XFont font, double width)
    {
        if (paragraph.Length == 0)
        {
            yield return string.Empty;
            yield break;
        }

        var line = new StringBuilder();
        foreach (string word in paragraph.Split(' '))
        {
            string candidate = line.Length == 0 ? word : line + " " + word;
            if (gfx.MeasureString(candidate, font).Width <= width)
            {
                line.Clear().Append(candidate);
                continue;
            }

            if (line.Length > 0)
            {
                yield return line.ToString();
                line.Clear();
            }

            // A word longer than the line is cut.
            string rest = word;
            while (gfx.MeasureString(rest, font).Width > width && rest.Length > 1)
            {
                int n = rest.Length - 1;
                while (n > 1 && gfx.MeasureString(rest[..n], font).Width > width)
                {
                    n--;
                }

                yield return rest[..n];
                rest = rest[n..];
            }

            line.Append(rest);
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    /// <summary>Microsoft Office when installed (best fidelity), else LibreOffice.</summary>
    private static ConvertResult OfficeToPdf(string input, ConvertOptions o, string tool)
    {
        string output = Out(input, o, string.Empty, ".pdf");
        string progId = tool switch
        {
            "word2pdf" => "Word.Application",
            "excel2pdf" => "Excel.Application",
            _ => "PowerPoint.Application",
        };

        if (Office.Available(progId))
        {
            try
            {
                Office.Run(progId, app =>
                {
                    app.DisplayAlerts = tool == "ppt2pdf" ? 1 : 0; // ppAlertsNone = 1, wdAlertsNone/Excel false = 0
                    switch (tool)
                    {
                        case "word2pdf":
                            dynamic doc = app.Documents.Open(input, false, true);
                            try
                            {
                                doc.ExportAsFixedFormat(output, 17); // wdExportFormatPDF
                            }
                            finally
                            {
                                doc.Close(false);
                            }

                            break;
                        case "excel2pdf":
                            dynamic book = app.Workbooks.Open(input, 0, true);
                            try
                            {
                                book.ExportAsFixedFormat(0, output); // xlTypePDF
                            }
                            finally
                            {
                                book.Close(false);
                            }

                            break;
                        default:
                            dynamic pres = app.Presentations.Open(input, -1, 0, 0); // read-only, untitled, no window
                            try
                            {
                                pres.SaveAs(output, 32); // ppSaveAsPDF
                            }
                            finally
                            {
                                pres.Close();
                            }

                            break;
                    }
                });
                if (File.Exists(output))
                {
                    return new([output]);
                }
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException or System.Reflection.TargetInvocationException)
            {
                Core.Diagnostics.Log.Warn($"Office could not convert {Path.GetExtension(input)}; trying LibreOffice.", ex);
            }
        }

        if (LibreOffice.Find() is { } soffice)
        {
            LibreOffice.ConvertToPdf(soffice, input, output);
            return new([output]);
        }

        throw new ConvertException(T("Convert_NeedOffice"));
    }

    // ---- Text from pictures and PDF (editable Word / Excel / text) --------------------------------------------

    private static async Task<ConvertResult> RecognizeAndSaveAsync(ConvertTool tool, string input, ConvertOptions o, IProgress<string>? progress, CancellationToken cancel)
    {
        var file = await Recognition.RecognizeAsync(input, o, progress, cancel);
        return SaveRecognized(tool, file, o, edited: null);
    }

    /// <summary>What the output of a recognizing tool is: .txt, .docx or .xlsx.</summary>
    public static string RecognizedKind(ConvertTool tool) => tool.Id switch
    {
        "ocr2word" or "pdf2word" => "docx",
        "ocr2excel" => "xlsx",
        _ => "txt",
    };

    /// <summary>Tools whose result can be read and corrected in the preview before it is saved.</summary>
    public static bool Recognizes(ConvertTool tool) =>
        tool.Id is "ocr" or "ocr2word" or "ocr2excel" or "pdf2txt" || (tool.Id == "pdf2word" && !Office.Available("Word.Application"));

    /// <summary>
    /// Writes a recognized file (as recognized, or as edited in the preview). The note says which font was used
    /// (Times New Roman when the original's font could not be told) and when OCR lacks Vietnamese.
    /// </summary>
    internal static ConvertResult SaveRecognized(ConvertTool tool, RecognizedFile file, ConvertOptions o, RecognizedEdit? edited)
    {
        if (edited is null && file.IsEmpty)
        {
            throw new ConvertException(T(tool.Id == "pdf2txt" ? "Convert_NoTextUseOcr" : "Convert_OcrNothing"));
        }

        var notes = new List<string>();
        if (file.Note is { } note)
        {
            notes.Add(note);
        }

        string kind = RecognizedKind(tool);
        string output;
        switch (kind)
        {
            case "docx":
                output = Out(file.Path, o, string.Empty, ".docx");
                DocxWriter.Write(output, edited?.Pages ?? file.Pages.Select(TextLayout.Paragraphs).ToList(), edited?.Font);
                break;
            case "xlsx":
                output = Out(file.Path, o, string.Empty, ".xlsx");
                XlsxWriter.Write(output, edited?.Sheets ?? Sheets(file), edited?.Font ?? file.Font);
                break;
            default:
                output = Out(file.Path, o, tool.Id == "ocr" ? " (OCR)" : string.Empty, ".txt");
                File.WriteAllText(output, edited?.Text ?? TextLayout.PlainText(file.Pages.Select(TextLayout.Paragraphs)), new UTF8Encoding(true));
                break;
        }

        if (kind != "txt")
        {
            string font = edited?.Font ?? file.Font;
            notes.Add(file.FontFound || edited?.Font is not null ? string.Format(Localization.Loc.Culture, T("Convert_FontUsed"), font) : T("Convert_FontFallback"));
        }

        return new([output], notes.Count > 0 ? string.Join("\n", notes) : null);
    }

    /// <summary>One sheet per page; rows that are mostly bold stay bold (headers).</summary>
    internal static IReadOnlyList<XlsxWriter.Sheet> Sheets(RecognizedFile file) =>
        file.Pages.Select((page, i) =>
        {
            var lines = TextLayout.Lines(page.Words);
            var bold = new HashSet<int>(Enumerable.Range(0, lines.Count).Where(r => lines[r].Bold));
            return new XlsxWriter.Sheet(string.Format(Localization.Loc.Culture, T("Convert_SheetName"), i + 1),
                TextLayout.Table(page).Select(r => (IReadOnlyList<string>)r).ToList(), bold);
        }).ToList();

    // ---- Images -----------------------------------------------------------------------------------------------------

    private static ConvertResult ConvertImage(string input, ConvertOptions o, string format, bool resize)
    {
        BitmapSource bitmap = LoadImage(input);
        if (resize)
        {
            int longest = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            int max = Math.Clamp(o.MaxSize, 16, 20000);
            if (longest > max)
            {
                double s = (double)max / longest;
                bitmap = new TransformedBitmap(bitmap, new ScaleTransform(s, s));
                bitmap.Freeze();
            }
        }

        BitmapEncoder encoder = format switch
        {
            "png" => new PngBitmapEncoder(),
            "bmp" => new BmpBitmapEncoder(),
            "tiff" => new TiffBitmapEncoder(),
            "gif" => new GifBitmapEncoder(),
            _ => new JpegBitmapEncoder { QualityLevel = Math.Clamp(o.Quality, 10, 100) },
        };
        var frame = format is "jpg" or "bmp" ? ToBgr(bitmap) : bitmap;
        encoder.Frames.Add(BitmapFrame.Create(frame));
        string suffix = resize ? T("Convert_SuffixResize") : format == "jpg" && SameFormat(input) == "jpg" ? T("Convert_SuffixCompress") : string.Empty;
        string ext = format == "tiff" ? ".tif" : "." + format;
        string output = Out(input, o, suffix, ext);
        using (var file = File.Create(output))
        {
            encoder.Save(file);
        }

        string? note = null;
        long before = new FileInfo(input).Length, after = new FileInfo(output).Length;
        if (before > 0)
        {
            note = string.Format(Localization.Loc.Culture, T("Convert_SizeResult"), Size(before), Size(after));
        }

        return new([output], note);
    }

    private static string SameFormat(string input) => Path.GetExtension(input).ToLowerInvariant() switch
    {
        ".png" => "png",
        ".bmp" => "bmp",
        ".gif" => "gif",
        ".tif" or ".tiff" => "tiff",
        _ => "jpg",
    };

    private static BitmapSource LoadImage(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            if (frame.Format != PixelFormats.Bgra32 && frame.Format != PixelFormats.Bgr24)
            {
                frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            }

            frame.Freeze();
            return ImageOrientation.Upright(frame, ImageOrientation.Read(path));
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or COMException or ArgumentException)
        {
            throw new ConvertException(string.Format(Localization.Loc.Culture, T("Convert_ImageUnsupported"), Path.GetFileName(path)));
        }
    }

    /// <summary>Transparent pixels become white (JPEG and BMP have no transparency).</summary>
    private static BitmapSource ToBgr(BitmapSource source)
    {
        if (source.Format == PixelFormats.Bgr24)
        {
            return source;
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new Rect(0, 0, source.PixelWidth, source.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, rect);
            dc.DrawImage(source, rect);
        }

        var target = new RenderTargetBitmap(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var bgr = new FormatConvertedBitmap(target, PixelFormats.Bgr24, null, 0);
        bgr.Freeze();
        return bgr;
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------------

    private static string T(string key) => Localization.Loc.T(key);

    private static string Size(long bytes) =>
        bytes >= 1 << 20 ? $"{bytes / 1048576.0:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    private static int PageCount(string input, ConvertOptions o)
    {
        using var doc = OpenPdf(input, PdfDocumentOpenMode.Import, o);
        return doc.PageCount;
    }

    private static PdfDocument OpenPdf(string path, PdfDocumentOpenMode mode, ConvertOptions o)
    {
        try
        {
            return string.IsNullOrEmpty(o.Password) ? PdfReader.Open(path, mode) : PdfReader.Open(path, o.Password, mode);
        }
        catch (PdfReaderException ex) when (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConvertException(string.IsNullOrEmpty(o.Password) ? T("Convert_NeedsPassword") : T("Convert_WrongPassword"));
        }
        catch (Exception ex) when (ex is PdfReaderException or InvalidOperationException or NotImplementedException or NotSupportedException)
        {
            Core.Diagnostics.Log.Warn($"PDF could not be opened ({Path.GetExtension(path)}).", ex);
            throw new ConvertException(string.Format(Localization.Loc.Culture, T("Convert_PdfUnreadable"), Path.GetFileName(path)));
        }
    }

    internal static async Task<WinPdf.PdfDocument> LoadWindowsPdfAsync(string path, ConvertOptions o)
    {
        try
        {
            var file = await WinStorage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            return string.IsNullOrEmpty(o.Password)
                ? await WinPdf.PdfDocument.LoadFromFileAsync(file)
                : await WinPdf.PdfDocument.LoadFromFileAsync(file, o.Password);
        }
        catch (Exception ex) when (ex.HResult == unchecked((int)0x8007052B))
        {
            throw new ConvertException(string.IsNullOrEmpty(o.Password) ? T("Convert_NeedsPassword") : T("Convert_WrongPassword"));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            Core.Diagnostics.Log.Warn("Windows could not open the PDF.", ex);
            throw new ConvertException(string.Format(Localization.Loc.Culture, T("Convert_PdfUnreadable"), Path.GetFileName(path)));
        }
    }

    private static string Save(PdfDocument doc, string path)
    {
        if (doc.PageCount == 0)
        {
            throw new ConvertException(T("Convert_NoPages"));
        }

        doc.Save(path);
        return path;
    }

    private static string OutDirectory(string input, ConvertOptions o)
    {
        string dir = o.OutputFolder is { Length: > 0 } chosen ? chosen : Path.GetDirectoryName(Path.GetFullPath(input))!;
        if (o.Staging is { } staging)
        {
            return staging.DirFor(dir);
        }

        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>"Báo cáo (đã gộp).pdf" next to the input (or in the chosen folder), never overwriting.</summary>
    private static string Out(string input, ConvertOptions o, string suffix, string extension) =>
        NameCollision.GetAvailablePath(OutDirectory(input, o), Path.GetFileNameWithoutExtension(input) + suffix + extension, false);

    /// <summary>A new folder for many outputs: "Báo cáo (ảnh)".</summary>
    private static string OutFolder(string input, ConvertOptions o, string suffix)
    {
        string folder = NameCollision.GetAvailablePath(OutDirectory(input, o), Path.GetFileNameWithoutExtension(input) + suffix, true);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void TryRemoveEmptyFolder(string folder)
    {
        try
        {
            if (!Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (IOException)
        {
        }
    }

    private static Task<ConvertResult> RunStaAsync(Func<ConvertResult> work)
    {
        var tcs = new TaskCompletionSource<ConvertResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(work());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Convert (Office)",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
