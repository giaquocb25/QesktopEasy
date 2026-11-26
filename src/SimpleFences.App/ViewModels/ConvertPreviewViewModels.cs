using System.Collections.ObjectModel;
using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SimpleFences.App.Localization;
using SimpleFences.App.Services.Conversion;
using SimpleFences.Core.Conversion;
using SimpleFences.Core.Diagnostics;

namespace SimpleFences.App.ViewModels;

/// <summary>One file written by a preview run: PDF pages, the image or the start of the text, or just its name and size.</summary>
public sealed partial class OutputPreviewItem : ObservableObject
{
    private bool _loaded;

    [ObservableProperty]
    private ImageSource? _image;

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private string _info = string.Empty;

    [ObservableProperty]
    private bool _isLoading;

    public OutputPreviewItem(string path, string? password)
    {
        Path = path;
        Password = password;
        Name = System.IO.Path.GetFileName(path);
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        Kind = ext == ".pdf" ? "pdf" : ConvertTools.Images.Contains(ext) ? "image" : ConvertTools.Text.Contains(ext) ? "text" : "other";
    }

    public string Path { get; }

    public string Name { get; }

    /// <summary>"pdf", "image", "text" or "other".</summary>
    public string Kind { get; }

    public bool IsPdf => Kind == "pdf";

    public bool IsImage => Kind == "image";

    public bool IsText => Kind == "text";

    public bool IsOther => Kind == "other";

    public ObservableCollection<ImageSource> Pages { get; } = [];

    private string? Password { get; }

    /// <summary>Shows at most this many pages of a PDF.</summary>
    public const int MaxPages = 24;

    public async Task LoadAsync()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        IsLoading = true;
        try
        {
            long size = new FileInfo(Path).Length;
            switch (Kind)
            {
                case "pdf":
                    var pdf = await ConvertEngine.LoadWindowsPdfAsync(Path, new ConvertOptions { Password = Password });
                    Info = Loc.F("Preview_PdfInfo", pdf.PageCount, Size(size));
                    for (uint i = 0; i < Math.Min(pdf.PageCount, MaxPages); i++)
                    {
                        using var page = pdf.GetPage(i);
                        Pages.Add(await Thumbnails.RenderPageAsync(page, 420));
                    }

                    if (pdf.PageCount > MaxPages)
                    {
                        Info += " · " + Loc.F("Preview_FirstPages", MaxPages);
                    }

                    break;
                case "image":
                    var full = await Task.Run(() => ImageSize(Path));
                    Image = await Task.Run(() => Thumbnails.LoadImage(Path, full.Width > 1800 ? 1800 : 0));
                    Info = Loc.F("Preview_ImageInfo", full.Width, full.Height, Size(size));
                    break;
                case "text":
                    string text = await File.ReadAllTextAsync(Path);
                    Text = text.Length > 20000 ? text[..20000] + "…" : text;
                    Info = Size(size);
                    break;
                default:
                    Info = Size(size);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn("Preview could not show an output.", ex);
            Info = Loc.T("Preview_CannotShow");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static (int Width, int Height) ImageSize(string path)
    {
        using var file = File.OpenRead(path);
        var frame = System.Windows.Media.Imaging.BitmapDecoder.Create(file, System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
            System.Windows.Media.Imaging.BitmapCacheOption.None).Frames[0];
        return (frame.PixelWidth, frame.PixelHeight);
    }

    internal static string Size(long bytes) =>
        bytes >= 1 << 20 ? $"{bytes / 1048576.0:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";
}

/// <summary>The outputs of a preview run, written to a private folder until the user keeps them.</summary>
public sealed partial class OutputPreviewViewModel : ObservableObject
{
    [ObservableProperty]
    private OutputPreviewItem? _selected;

    public OutputPreviewViewModel(PreviewStaging staging, ConvertResult result, string? password)
    {
        Staging = staging;
        Result = result;
        foreach (string output in result.Outputs)
        {
            Items.Add(new OutputPreviewItem(output, password));
        }

        Note = result.Note ?? string.Empty;
        Selected = Items.FirstOrDefault();
    }

    public PreviewStaging Staging { get; }

    public ConvertResult Result { get; }

    public ObservableCollection<OutputPreviewItem> Items { get; } = [];

    public bool HasSeveral => Items.Count > 1;

    public string Note { get; }

    public bool HasNote => Note.Length > 0;

    partial void OnSelectedChanged(OutputPreviewItem? value) => _ = value?.LoadAsync();
}

/// <summary>One paragraph of a recognized Word document, editable in the preview.</summary>
public sealed partial class ParagraphPreview : ObservableObject
{
    private const double Zoom = 1.0;

    [ObservableProperty]
    private string _text;

    [ObservableProperty]
    private FontFamily _font;

    public ParagraphPreview(DocParagraph paragraph, bool pageStart, int pageNumber)
    {
        Paragraph = paragraph;
        _text = paragraph.Text;
        var main = paragraph.Main;
        _font = new FontFamily(main.Font);
        FontSize = Math.Clamp(main.Size, 6, 72) * 96 / 72 * Zoom;
        Weight = main.Bold ? FontWeights.Bold : FontWeights.Normal;
        Style = main.Italic ? FontStyles.Italic : FontStyles.Normal;
        Align = paragraph.Align switch
        {
            ParagraphAlign.Center => TextAlignment.Center,
            ParagraphAlign.Right => TextAlignment.Right,
            ParagraphAlign.Justify => TextAlignment.Justify,
            _ => TextAlignment.Left,
        };
        Margin = new Thickness(Math.Min(paragraph.Indent, 200) * 96 / 72 * Zoom, Math.Min(paragraph.SpaceBefore, 30) * Zoom, 0, 0);
        PageStart = pageStart;
        PageLabel = Loc.F("Convert_SheetName", pageNumber);
    }

    public DocParagraph Paragraph { get; }

    public double FontSize { get; }

    public FontWeight Weight { get; }

    public FontStyle Style { get; }

    public TextAlignment Align { get; }

    public Thickness Margin { get; }

    /// <summary>First paragraph of a page after the first: a page separator is drawn above it.</summary>
    public bool PageStart { get; }

    public string PageLabel { get; }

    /// <summary>The paragraph to write: unchanged text keeps its runs (mixed bold); edited text takes the main format.</summary>
    public DocParagraph ToParagraph()
    {
        if (Text == Paragraph.Text)
        {
            return Paragraph;
        }

        var edited = new DocParagraph { Align = Paragraph.Align, Indent = Paragraph.Indent, SpaceBefore = Paragraph.SpaceBefore };
        edited.Tabs.AddRange(Paragraph.Tabs);
        edited.Runs.Add(Paragraph.Main with { Text = Text.Replace("\r\n", " ").Replace('\n', ' ') });
        return edited;
    }
}

/// <summary>One sheet (page) of a recognized table, editable in the preview.</summary>
public sealed class SheetPreview(string name, DataTable table, IReadOnlySet<int> boldRows)
{
    public string Name { get; } = name;

    public DataTable Table { get; } = table;

    public IReadOnlySet<int> BoldRows { get; } = boldRows;

    internal XlsxWriter.Sheet ToSheet()
    {
        var rows = Table.Rows.Cast<DataRow>()
            .Select(r => (IReadOnlyList<string>)r.ItemArray.Select(v => v?.ToString() ?? string.Empty).ToList())
            .ToList();
        // Trailing empty cells are not written.
        rows = rows.Select(r => (IReadOnlyList<string>)r.Take(r.Count - r.Reverse().TakeWhile(c => c.Length == 0).Count()).ToList()).ToList();
        return new XlsxWriter.Sheet(Name, rows, BoldRows);
    }
}

/// <summary>A recognized file in the preview: its text, paragraphs or sheets, as the user corrected them.</summary>
public sealed partial class RecognizedFilePreview : ObservableObject
{
    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private SheetPreview? _selectedSheet;

    public RecognizedFilePreview(RecognizedFile file, string kind)
    {
        File = file;
        Name = System.IO.Path.GetFileName(file.Path);
        var pages = file.Pages.Select(TextLayout.Paragraphs).ToList();
        Pages = pages;
        switch (kind)
        {
            case "docx":
                for (int i = 0; i < pages.Count; i++)
                {
                    for (int k = 0; k < pages[i].Paragraphs.Count; k++)
                    {
                        Paragraphs.Add(new ParagraphPreview(pages[i].Paragraphs[k], i > 0 && k == 0, i + 1));
                    }
                }

                break;
            case "xlsx":
                foreach (var sheet in ConvertEngine.Sheets(file))
                {
                    int columns = Math.Max(1, sheet.Rows.Count == 0 ? 1 : sheet.Rows.Max(r => r.Count));
                    var table = new DataTable(sheet.Name);
                    for (int c = 0; c < columns; c++)
                    {
                        table.Columns.Add(XlsxWriter.ColumnName(c), typeof(string));
                    }

                    foreach (var row in sheet.Rows)
                    {
                        table.Rows.Add(Enumerable.Range(0, columns).Select(c => (object)(c < row.Count ? row[c] : string.Empty)).ToArray());
                    }

                    Sheets.Add(new SheetPreview(sheet.Name, table, sheet.BoldRows ?? new HashSet<int>()));
                }

                SelectedSheet = Sheets.FirstOrDefault();
                break;
            default:
                Text = TextLayout.PlainText(pages);
                break;
        }
    }

    public RecognizedFile File { get; }

    public string Name { get; }

    public IReadOnlyList<DocPage> Pages { get; }

    public ObservableCollection<ParagraphPreview> Paragraphs { get; } = [];

    public ObservableCollection<SheetPreview> Sheets { get; } = [];

    public bool HasSeveralSheets => Sheets.Count > 1;

    public bool IsEmpty => File.IsEmpty;
}

/// <summary>A font choice in the preview: the original's font (null) or another installed font.</summary>
public sealed record FontChoice(string? Family, string Label);

/// <summary>
/// The preview of a recognizing tool (picture/scan → Word, Excel or text): what was read, editable, with the font the
/// original used (or Times New Roman when it could not be told) and a choice of another font.
/// </summary>
public sealed partial class RecognizedPreviewViewModel : ObservableObject
{
    private static readonly string[] CommonFonts =
        ["Times New Roman", "Arial", "Calibri", "Cambria", "Tahoma", "Verdana", "Segoe UI", "Georgia", "Courier New"];

    [ObservableProperty]
    private RecognizedFilePreview? _selected;

    [ObservableProperty]
    private FontChoice? _font;

    public RecognizedPreviewViewModel(ConvertTool tool, IReadOnlyList<RecognizedFile> files)
    {
        Tool = tool;
        Kind = ConvertEngine.RecognizedKind(tool);
        foreach (var file in files)
        {
            Files.Add(new RecognizedFilePreview(file, Kind));
        }

        var first = files.FirstOrDefault();
        string original = first?.Font ?? TextLayout.FallbackFont;
        Fonts.Add(new FontChoice(null, first?.FontFound == true ? Loc.F("Preview_FontOriginal", original) : Loc.F("Preview_FontFallback", original)));
        foreach (string family in CommonFonts.Where(f => InstalledFonts.Has(f)))
        {
            Fonts.Add(new FontChoice(family, family));
        }

        _font = Fonts[0];
        Selected = Files.FirstOrDefault();
        Note = string.Join("\n", files.Select(f => f.Note).OfType<string>().Distinct());
    }

    public ConvertTool Tool { get; }

    /// <summary>"txt", "docx" or "xlsx".</summary>
    public string Kind { get; }

    public bool IsText => Kind == "txt";

    public bool IsWord => Kind == "docx";

    public bool IsExcel => Kind == "xlsx";

    public bool ShowFont => Kind != "txt";

    public ObservableCollection<RecognizedFilePreview> Files { get; } = [];

    public bool HasSeveral => Files.Count > 1;

    public ObservableCollection<FontChoice> Fonts { get; } = [];

    public string Note { get; }

    public bool HasNote => Note.Length > 0;

    partial void OnFontChanged(FontChoice? value)
    {
        foreach (var file in Files)
        {
            foreach (var paragraph in file.Paragraphs)
            {
                paragraph.Font = new FontFamily(value?.Family ?? paragraph.Paragraph.Main.Font);
            }
        }
    }

    /// <summary>What to write for <paramref name="file"/>, with the user's corrections.</summary>
    internal RecognizedEdit Edit(RecognizedFilePreview file)
    {
        string? font = Font?.Family;
        return Kind switch
        {
            "docx" => new RecognizedEdit(Pages: Rebuild(file), Font: font),
            "xlsx" => new RecognizedEdit(Sheets: file.Sheets.Select(s => s.ToSheet()).ToList(), Font: font),
            _ => new RecognizedEdit(Text: file.Text),
        };
    }

    private static IReadOnlyList<DocPage> Rebuild(RecognizedFilePreview file)
    {
        var result = new List<DocPage>();
        int k = 0;
        foreach (var page in file.Pages)
        {
            var paragraphs = new List<DocParagraph>();
            for (int i = 0; i < page.Paragraphs.Count; i++, k++)
            {
                var edited = file.Paragraphs[k].ToParagraph();
                if (edited.Text.Trim().Length > 0 || page.Paragraphs[i].Text.Trim().Length == 0)
                {
                    paragraphs.Add(edited);
                }
            }

            result.Add(page with { Paragraphs = paragraphs });
        }

        return result;
    }
}
