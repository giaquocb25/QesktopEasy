using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using SimpleFences.Core.Conversion;

namespace SimpleFences.App.Services.Conversion;

/// <summary>
/// Writes rebuilt pages as a Word document (.docx, Office Open XML) without needing Word: each paragraph keeps its font,
/// size, bold/italic, alignment, indent and spacing, each source page starts a new page, and the document's default font
/// is the main font so text typed later matches.
/// </summary>
internal static class DocxWriter
{
    public static void Write(string path, IReadOnlyList<DocPage> pages, string? fontOverride = null)
    {
        var all = pages.SelectMany(p => p.Paragraphs).SelectMany(p => p.Runs).ToList();
        string mainFont = fontOverride ?? (all.Count == 0 ? TextLayout.FallbackFont
            : all.GroupBy(r => r.Font).OrderByDescending(g => g.Sum(r => r.Text.Length)).First().Key);
        double mainSize = all.Count == 0 ? 12 : all.GroupBy(r => r.Size).OrderByDescending(g => g.Sum(r => r.Text.Length)).First().Key;

        var body = new StringBuilder();
        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            bool first = true;
            foreach (var paragraph in page.Paragraphs)
            {
                AppendParagraph(body, paragraph, pageBreakBefore: i > 0 && first, fontOverride);
                first = false;
            }

            if (page.Paragraphs.Count == 0)
            {
                body.Append(i > 0 ? "<w:p><w:pPr><w:pageBreakBefore/></w:pPr></w:p>" : "<w:p/>");
            }
        }

        var size = pages.Count > 0 ? pages[0] : new DocPage(595.3, 841.9, 72, 72, 72, []);
        double width = Math.Clamp(size.Width, 144, 1584), height = Math.Clamp(size.Height, 144, 1584);
        body.Append(Invariant($"<w:sectPr><w:pgSz w:w=\"{Twips(width)}\" w:h=\"{Twips(height)}\"{(width > height ? " w:orient=\"landscape\"" : string.Empty)}/>"))
            .Append(Invariant($"<w:pgMar w:top=\"{Twips(size.MarginTop)}\" w:right=\"{Twips(size.MarginRight)}\" w:bottom=\"{Twips(Math.Min(size.MarginTop, 72))}\" w:left=\"{Twips(size.MarginLeft)}\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/>"))
            .Append("</w:sectPr>");

        using var file = File.Create(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        Package.Add(zip, "[Content_Types].xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
            + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>"
            + "</Types>");
        Package.Add(zip, "_rels/.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>"
            + "</Relationships>");
        Package.Add(zip, "word/_rels/document.xml.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
            + "</Relationships>");
        string font = Escape(mainFont);
        Package.Add(zip, "word/styles.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
            + "<w:docDefaults><w:rPrDefault><w:rPr>"
            + $"<w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\" w:cs=\"{font}\" w:eastAsia=\"{font}\"/>"
            + Invariant($"<w:sz w:val=\"{HalfPoints(mainSize)}\"/><w:szCs w:val=\"{HalfPoints(mainSize)}\"/><w:lang w:val=\"vi-VN\"/>")
            + "</w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"0\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>"
            + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>"
            + "</w:styles>");
        Package.Add(zip, "word/document.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
            + body + "</w:body></w:document>");
    }

    private static void AppendParagraph(StringBuilder body, DocParagraph paragraph, bool pageBreakBefore, string? fontOverride)
    {
        body.Append("<w:p><w:pPr>");
        if (pageBreakBefore)
        {
            body.Append("<w:pageBreakBefore/>");
        }

        if (paragraph.Tabs.Count > 0)
        {
            body.Append("<w:tabs>");
            foreach (double tab in paragraph.Tabs.Where(t => t > 0).Distinct().Order())
            {
                body.Append(Invariant($"<w:tab w:val=\"left\" w:pos=\"{Twips(tab)}\"/>"));
            }

            body.Append("</w:tabs>");
        }

        if (paragraph.SpaceBefore > 0)
        {
            body.Append(Invariant($"<w:spacing w:before=\"{Twips(paragraph.SpaceBefore)}\"/>"));
        }

        if (paragraph.Indent > 0)
        {
            body.Append(Invariant($"<w:ind w:left=\"{Twips(paragraph.Indent)}\"/>"));
        }

        string? jc = paragraph.Align switch
        {
            ParagraphAlign.Center => "center",
            ParagraphAlign.Right => "right",
            ParagraphAlign.Justify => "both",
            _ => null,
        };
        if (jc is not null)
        {
            body.Append("<w:jc w:val=\"").Append(jc).Append("\"/>");
        }

        body.Append("</w:pPr>");
        foreach (var run in paragraph.Runs)
        {
            string font = Escape(fontOverride ?? run.Font);
            body.Append("<w:r><w:rPr>")
                .Append($"<w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\" w:cs=\"{font}\"/>")
                .Append(run.Bold ? "<w:b/><w:bCs/>" : string.Empty)
                .Append(run.Italic ? "<w:i/><w:iCs/>" : string.Empty)
                .Append(Invariant($"<w:sz w:val=\"{HalfPoints(run.Size)}\"/><w:szCs w:val=\"{HalfPoints(run.Size)}\"/>"))
                .Append("</w:rPr>");
            string[] parts = run.Text.Split('\t');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    body.Append("<w:tab/>");
                }

                if (parts[i].Length > 0)
                {
                    body.Append("<w:t xml:space=\"preserve\">").Append(Escape(parts[i])).Append("</w:t>");
                }
            }

            body.Append("</w:r>");
        }

        body.Append("</w:p>");
    }

    private static int Twips(double points) => (int)Math.Round(points * 20);

    private static int HalfPoints(double points) => (int)Math.Round(Math.Clamp(points, 1, 1638) * 2);

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    internal static string Escape(string s) => SecurityElement.Escape(Package.Clean(s)) ?? string.Empty;
}

/// <summary>
/// Writes tables as an Excel workbook (.xlsx) without needing Excel: one sheet per page, numbers stored as numbers,
/// column widths from the text, the source font as the workbook font.
/// </summary>
internal static class XlsxWriter
{
    public sealed record Sheet(string Name, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlySet<int>? BoldRows = null);

    public static void Write(string path, IReadOnlyList<Sheet> sheets, string font, double fontSize = 11)
    {
        if (sheets.Count == 0)
        {
            sheets = [new Sheet("Sheet1", [])];
        }

        using var file = File.Create(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        var types = new StringBuilder()
            .Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>")
            .Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">")
            .Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>")
            .Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>")
            .Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>")
            .Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        var workbook = new StringBuilder()
            .Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>")
            .Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
        var rels = new StringBuilder()
            .Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>")
            .Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < sheets.Count; i++)
        {
            int n = i + 1;
            types.Append($"<Override PartName=\"/xl/worksheets/sheet{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            workbook.Append($"<sheet name=\"{DocxWriter.Escape(SheetName(sheets[i].Name, n, names))}\" sheetId=\"{n}\" r:id=\"rId{n}\"/>");
            rels.Append($"<Relationship Id=\"rId{n}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{n}.xml\"/>");
            Package.Add(zip, $"xl/worksheets/sheet{n}.xml", SheetXml(sheets[i]));
        }

        rels.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
        Package.Add(zip, "[Content_Types].xml", types.Append("</Types>").ToString());
        Package.Add(zip, "_rels/.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
            + "</Relationships>");
        Package.Add(zip, "xl/workbook.xml", workbook.Append("</sheets></workbook>").ToString());
        Package.Add(zip, "xl/_rels/workbook.xml.rels", rels.Append("</Relationships>").ToString());
        string f = DocxWriter.Escape(font);
        string sz = Math.Clamp(fontSize, 6, 72).ToString("0.#", CultureInfo.InvariantCulture);
        Package.Add(zip, "xl/styles.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
            + $"<fonts count=\"2\"><font><sz val=\"{sz}\"/><name val=\"{f}\"/></font><font><b/><sz val=\"{sz}\"/><name val=\"{f}\"/></font></fonts>"
            + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
            + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
            + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
            + "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
            + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>"
            + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment wrapText=\"1\" vertical=\"top\"/></xf></cellXfs>"
            + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>"
            + "</styleSheet>");
    }

    private static string SheetXml(Sheet sheet)
    {
        var xml = new StringBuilder()
            .Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>")
            .Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        int columns = sheet.Rows.Count == 0 ? 0 : sheet.Rows.Max(r => r.Count);
        if (columns > 0)
        {
            xml.Append("<cols>");
            // Widths come from the table rows: a line of text in one cell simply runs over the empty cells next to it.
            var tableRows = sheet.Rows.Where(r => r.Count(v => v.Length > 0) > 1).ToList();
            var measured = tableRows.Count > 0 ? tableRows : sheet.Rows.ToList();
            for (int c = 0; c < columns; c++)
            {
                int longest = measured.Where(r => c < r.Count).Select(r => r[c].Length).DefaultIfEmpty(0).Max();
                double width = Math.Clamp(longest * 1.1 + 2, 6, 60);
                xml.Append(string.Create(CultureInfo.InvariantCulture, $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{width:0.#}\" customWidth=\"1\"/>"));
            }

            xml.Append("</cols>");
        }

        xml.Append("<sheetData>");
        for (int r = 0; r < sheet.Rows.Count; r++)
        {
            xml.Append($"<row r=\"{r + 1}\">");
            bool bold = sheet.BoldRows?.Contains(r) == true;
            for (int c = 0; c < sheet.Rows[r].Count; c++)
            {
                string value = sheet.Rows[r][c];
                if (value.Length == 0)
                {
                    continue;
                }

                string reference = ColumnName(c) + (r + 1).ToString(CultureInfo.InvariantCulture);
                string style = bold ? " s=\"1\"" : value.Length > 60 ? " s=\"2\"" : string.Empty;
                if (TextLayout.Number(value) is { } number)
                {
                    xml.Append($"<c r=\"{reference}\"{style}><v>{number.ToString("R", CultureInfo.InvariantCulture)}</v></c>");
                }
                else
                {
                    xml.Append($"<c r=\"{reference}\" t=\"inlineStr\"{style}><is><t xml:space=\"preserve\">{DocxWriter.Escape(value)}</t></is></c>");
                }
            }

            xml.Append("</row>");
        }

        return xml.Append("</sheetData></worksheet>").ToString();
    }

    /// <summary>A, B, … Z, AA, AB …</summary>
    public static string ColumnName(int index)
    {
        string name = string.Empty;
        for (int n = index + 1; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + (n - 1) % 26) + name;
        }

        return name;
    }

    /// <summary>Excel sheet names: at most 31 characters, none of : \ / ? * [ ], unique.</summary>
    private static string SheetName(string name, int index, HashSet<string> used)
    {
        string clean = new string(name.Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']')).ToArray()).Trim();
        if (clean.Length == 0)
        {
            clean = "Sheet" + index.ToString(CultureInfo.InvariantCulture);
        }

        clean = clean.Length > 31 ? clean[..31] : clean;
        string candidate = clean;
        for (int n = 2; !used.Add(candidate); n++)
        {
            string suffix = " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
            candidate = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }

        return candidate;
    }
}

internal static class Package
{
    public static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    /// <summary>XML 1.0 does not allow most control characters (tabs are written as w:tab).</summary>
    public static string Clean(string s) => new(s.Where(c => c == '\t' || c >= ' ').ToArray());
}
