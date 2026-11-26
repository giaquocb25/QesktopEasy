using System.IO;

namespace SimpleFences.App.Services.Conversion;

public enum ToolCategory
{
    Organize,
    Recognize,
    FromPdf,
    ToPdf,
    Edit,
    Security,
    Image,
}

/// <summary>Which option controls a tool shows.</summary>
[Flags]
public enum ToolOptions
{
    None = 0,
    Pages = 1,
    PagesRequired = 2,
    Angle = 4,
    Text = 8,
    Password = 16,
    ImageFormat = 32,
    Quality = 64,
    Dpi = 128,
    MaxSize = 256,
}

/// <summary>
/// One tool of the converter. <paramref name="Inputs"/> are accepted extensions (lower case, with the dot).
/// <paramref name="Combines"/> tools make one file from all inputs, in the listed order (merge, images to PDF); the others
/// handle each input on its own (several files = a batch).
/// </summary>
public sealed record ConvertTool(string Id, ToolCategory Category, string Glyph, IReadOnlyList<string> Inputs, ToolOptions Options, bool Combines = false)
{
    public bool Accepts(string path) => Inputs.Contains(Path.GetExtension(path).ToLowerInvariant());

    public bool Has(ToolOptions option) => (Options & option) == option;
}

public static class ConvertTools
{
    public static readonly IReadOnlyList<string> Pdf = [".pdf"];

    /// <summary>Formats Windows can decode (HEIC and WebP need the free Windows extensions, installed on most PCs).</summary>
    public static readonly IReadOnlyList<string> Images = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".heif", ".webp", ".jfif", ".ico"];

    public static readonly IReadOnlyList<string> Word = [".doc", ".docx", ".docm", ".odt", ".rtf", ".wpd"];
    public static readonly IReadOnlyList<string> Excel = [".xls", ".xlsx", ".xlsm", ".ods", ".csv"];
    public static readonly IReadOnlyList<string> PowerPoint = [".ppt", ".pptx", ".pps", ".ppsx", ".odp"];
    public static readonly IReadOnlyList<string> Text = [".txt", ".md", ".log", ".csv", ".json", ".xml", ".ini"];

    public static readonly IReadOnlyList<ConvertTool> All =
    [
        // Organize
        new("merge", ToolCategory.Organize, "", Pdf, ToolOptions.None, Combines: true),
        new("split", ToolCategory.Organize, "", Pdf, ToolOptions.Pages),
        new("extract", ToolCategory.Organize, "", Pdf, ToolOptions.Pages | ToolOptions.PagesRequired),
        new("delete", ToolCategory.Organize, "", Pdf, ToolOptions.Pages | ToolOptions.PagesRequired),
        new("reorder", ToolCategory.Organize, "", Pdf, ToolOptions.Pages | ToolOptions.PagesRequired),
        new("rotate", ToolCategory.Organize, "", Pdf, ToolOptions.Pages | ToolOptions.Angle),

        // Pictures and scans to editable text
        new("ocr2word", ToolCategory.Recognize, "", [.. Pdf, .. Images], ToolOptions.None),
        new("ocr2excel", ToolCategory.Recognize, "", [.. Pdf, .. Images], ToolOptions.None),
        new("ocr", ToolCategory.Recognize, "", [.. Pdf, .. Images], ToolOptions.None),

        // From PDF
        new("pdf2word", ToolCategory.FromPdf, "", Pdf, ToolOptions.None),
        new("pdf2jpg", ToolCategory.FromPdf, "", Pdf, ToolOptions.Pages | ToolOptions.Dpi),
        new("pdf2png", ToolCategory.FromPdf, "", Pdf, ToolOptions.Pages | ToolOptions.Dpi),
        new("pdf2txt", ToolCategory.FromPdf, "", Pdf, ToolOptions.None),
        new("pdfimages", ToolCategory.FromPdf, "", Pdf, ToolOptions.None),

        // To PDF
        new("img2pdf", ToolCategory.ToPdf, "", Images, ToolOptions.None, Combines: true),
        new("word2pdf", ToolCategory.ToPdf, "", Word, ToolOptions.None),
        new("excel2pdf", ToolCategory.ToPdf, "", Excel, ToolOptions.None),
        new("ppt2pdf", ToolCategory.ToPdf, "", PowerPoint, ToolOptions.None),
        new("txt2pdf", ToolCategory.ToPdf, "", Text, ToolOptions.None),

        // Edit
        new("pagenum", ToolCategory.Edit, "", Pdf, ToolOptions.None),
        new("watermark", ToolCategory.Edit, "", Pdf, ToolOptions.Text),
        new("compress", ToolCategory.Edit, "", Pdf, ToolOptions.None),

        // Security
        new("protect", ToolCategory.Security, "", Pdf, ToolOptions.Password),
        new("unlock", ToolCategory.Security, "", Pdf, ToolOptions.Password),

        // Images
        new("imgconvert", ToolCategory.Image, "", Images, ToolOptions.ImageFormat | ToolOptions.Quality),
        new("imgresize", ToolCategory.Image, "", Images, ToolOptions.MaxSize),
        new("imgcompress", ToolCategory.Image, "", Images, ToolOptions.Quality),
    ];

    public static ConvertTool? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    /// <summary>Tools that can take every one of <paramref name="files"/> (the "files you dropped" suggestions).</summary>
    public static IReadOnlyList<ConvertTool> For(IReadOnlyList<string> files) =>
        files.Count == 0 ? [] : All.Where(t => files.All(t.Accepts)).ToList();
}
