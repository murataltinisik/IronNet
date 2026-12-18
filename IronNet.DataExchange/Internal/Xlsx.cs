using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace IronNet.DataExchange.Internal;

/// <summary>A cell to write: text, or a number with an optional date style.</summary>
internal readonly record struct OutCell(CellKind Kind, string Value);

/// <summary>
/// Minimal Office Open XML spreadsheet writer and reader. Writing produces one
/// worksheet with inline strings (no shared string table to keep in memory),
/// a bold, frozen header row and real date cells. Reading takes the first
/// worksheet and understands shared strings, inline strings, booleans and numbers.
/// </summary>
internal static class Xlsx
{
    private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    // Style indexes in styles.xml below.
    private const int DateStyle = 1;
    private const int DateTimeStyle = 2;
    private const int HeaderStyle = 3;

    /// <summary>Hard cap on columns: Excel's own limit (XFD).</summary>
    private const int MaxColumns = 16_384;

    // ---------------------------------------------------------------- writing

    /// <summary>Writes the workbook into <paramref name="output"/>, which must accept synchronous writes (a MemoryStream).</summary>
    public static async Task WriteAsync(Stream output, string sheetName, IReadOnlyList<string> headers,
        IAsyncEnumerable<OutCell[]> rows, CancellationToken cancellationToken)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);

        WritePart(zip, "[Content_Types].xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
        WritePart(zip, "_rels/.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        WritePart(zip, "xl/_rels/workbook.xml.rels",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
        // 14 = short date, 22 = date and time: built-in formats that follow the reader's locale.
        WritePart(zip, "xl/styles.xml",
            """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="22" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""");

        using (var stream = zip.CreateEntry("xl/workbook.xml", CompressionLevel.Optimal).Open())
        using (var xml = XmlWriter.Create(stream, Settings()))
        {
            xml.WriteStartElement("workbook", MainNs);
            xml.WriteAttributeString("xmlns", "r", null, RelNs);
            xml.WriteStartElement("sheets", MainNs);
            xml.WriteStartElement("sheet", MainNs);
            xml.WriteAttributeString("name", SheetName(sheetName));
            xml.WriteAttributeString("sheetId", "1");
            xml.WriteAttributeString("id", RelNs, "rId1");
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        using (var stream = zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Optimal).Open())
        using (var xml = XmlWriter.Create(stream, Settings()))
        {
            xml.WriteStartElement("worksheet", MainNs);

            // Header stays visible while scrolling.
            xml.WriteStartElement("sheetViews", MainNs);
            xml.WriteStartElement("sheetView", MainNs);
            xml.WriteAttributeString("workbookViewId", "0");
            xml.WriteStartElement("pane", MainNs);
            xml.WriteAttributeString("ySplit", "1");
            xml.WriteAttributeString("topLeftCell", "A2");
            xml.WriteAttributeString("activePane", "bottomLeft");
            xml.WriteAttributeString("state", "frozen");
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();

            xml.WriteStartElement("sheetData", MainNs);

            int rowNumber = 1;
            WriteRow(xml, rowNumber, headers.Select(h => new OutCell(CellKind.Text, h)).ToArray(), HeaderStyle);
            await foreach (OutCell[] row in rows.WithCancellation(cancellationToken))
            {
                WriteRow(xml, ++rowNumber, row, style: null);
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }

    private static void WriteRow(XmlWriter xml, int rowNumber, OutCell[] cells, int? style)
    {
        xml.WriteStartElement("row", MainNs);
        xml.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture));

        for (int column = 0; column < cells.Length; column++)
        {
            OutCell cell = cells[column];
            // Empty cells are simply left out, as Excel does.
            if (cell.Value.Length == 0) continue;

            xml.WriteStartElement("c", MainNs);
            xml.WriteAttributeString("r", ColumnName(column) + rowNumber.ToString(CultureInfo.InvariantCulture));

            int? cellStyle = cell.Kind switch
            {
                CellKind.Date => DateStyle,
                CellKind.DateTime => DateTimeStyle,
                _ => style
            };
            if (cellStyle is { } s) xml.WriteAttributeString("s", s.ToString(CultureInfo.InvariantCulture));

            switch (cell.Kind)
            {
                case CellKind.Text:
                    xml.WriteAttributeString("t", "inlineStr");
                    xml.WriteStartElement("is", MainNs);
                    xml.WriteStartElement("t", MainNs);
                    xml.WriteAttributeString("xml", "space", null, "preserve");
                    xml.WriteString(XmlSafe(cell.Value));
                    xml.WriteEndElement();
                    xml.WriteEndElement();
                    break;
                case CellKind.Boolean:
                    xml.WriteAttributeString("t", "b");
                    xml.WriteElementString("v", MainNs, cell.Value);
                    break;
                default:
                    xml.WriteElementString("v", MainNs, cell.Value);
                    break;
            }

            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static void WritePart(ZipArchive zip, string name, string content)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }

    private static XmlWriterSettings Settings() => new() { Encoding = new UTF8Encoding(false) };

    /// <summary>Excel refuses names over 31 characters or with []:*?/\ in them.</summary>
    private static string SheetName(string name)
    {
        var cleaned = new string(name.Where(c => "[]:*?/\\".IndexOf(c) < 0 && !char.IsControl(c)).ToArray()).Trim('\'', ' ');
        if (cleaned.Length == 0) cleaned = "Data";
        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }

    /// <summary>
    /// Removes characters XML 1.0 cannot carry (most control characters, lone
    /// surrogates); XmlWriter would throw on them and fail the whole export.
    /// </summary>
    private static string XmlSafe(string text)
    {
        int invalid = text.AsSpan().IndexOfAnyExceptInRange('\u0020', '\uD7FF');
        if (invalid < 0) return text;

        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                builder.Append(c).Append(text[++i]);
            }
            else if (XmlConvert.IsXmlChar(c))
            {
                builder.Append(c);
            }
        }
        return builder.ToString();
    }

    /// <summary>0 → A, 25 → Z, 26 → AA.</summary>
    internal static string ColumnName(int index)
    {
        var name = new StringBuilder();
        for (int n = index + 1; n > 0; n = (n - 1) / 26)
            name.Insert(0, (char)('A' + (n - 1) % 26));
        return name.ToString();
    }

    // ---------------------------------------------------------------- reading

    /// <summary>
    /// Reads the rows of the first worksheet. <paramref name="maxBytes"/> caps
    /// the uncompressed bytes taken from the archive in total, which is what
    /// stops a zip bomb (a few KB that inflates to gigabytes).
    /// </summary>
    public static List<RawRow> Read(Stream input, long maxBytes, int maxCellLength, int maxRows)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            throw new ImportLimitException(ImportLimit.InvalidFile);
        }

        using (zip)
        {
            var budget = new ByteBudget(maxBytes);
            try
            {
                (string sheetPath, string? sharedStringsPath) = Locate(zip, budget);
                List<string> sharedStrings = sharedStringsPath is null ? [] : ReadSharedStrings(zip, sharedStringsPath, budget, maxCellLength);
                return ReadSheet(zip, sheetPath, sharedStrings, budget, maxCellLength, maxRows);
            }
            catch (Exception e) when (e is XmlException or InvalidDataException or FormatException)
            {
                throw new ImportLimitException(ImportLimit.InvalidFile);
            }
        }
    }

    /// <summary>The first sheet's and the shared strings' part names, following the package relationships.</summary>
    private static (string Sheet, string? SharedStrings) Locate(ZipArchive zip, ByteBudget budget)
    {
        string workbookPath = "xl/workbook.xml";
        foreach (var (type, target) in Relationships(zip, "_rels/.rels", budget))
        {
            if (type.EndsWith("/officeDocument", StringComparison.Ordinal)) workbookPath = Resolve("", target);
        }

        string folder = workbookPath.Contains('/') ? workbookPath[..(workbookPath.LastIndexOf('/') + 1)] : "";
        string relsPath = folder + "_rels/" + workbookPath[folder.Length..] + ".rels";
        var targets = new Dictionary<string, string>();
        string? sharedStrings = null;

        foreach (var (type, target, id) in RelationshipsWithIds(zip, relsPath, budget))
        {
            targets[id] = Resolve(folder, target);
            if (type.EndsWith("/sharedStrings", StringComparison.Ordinal)) sharedStrings = Resolve(folder, target);
        }

        string? firstSheetId = null;
        using (var xml = Open(zip, workbookPath, budget) ?? throw new ImportLimitException(ImportLimit.InvalidFile))
        {
            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "sheet")
                {
                    firstSheetId = xml.GetAttribute("id", RelNs);
                    break;
                }
            }
        }

        string sheet = firstSheetId is not null && targets.TryGetValue(firstSheetId, out var path)
            ? path
            : folder + "worksheets/sheet1.xml";
        return (sheet, sharedStrings);
    }

    private static IEnumerable<(string Type, string Target)> Relationships(ZipArchive zip, string path, ByteBudget budget)
        => RelationshipsWithIds(zip, path, budget).Select(r => (r.Type, r.Target));

    private static List<(string Type, string Target, string Id)> RelationshipsWithIds(ZipArchive zip, string path, ByteBudget budget)
    {
        var result = new List<(string, string, string)>();
        using var xml = Open(zip, path, budget);
        if (xml is null) return result;
        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "Relationship" && xml.NamespaceURI == PackageRelNs
                && xml.GetAttribute("TargetMode") != "External")
            {
                result.Add((xml.GetAttribute("Type") ?? "", xml.GetAttribute("Target") ?? "", xml.GetAttribute("Id") ?? ""));
            }
        }
        return result;
    }

    /// <summary>Package targets are relative to the part's folder, or absolute from the root with a leading "/".</summary>
    private static string Resolve(string folder, string target)
    {
        if (target.StartsWith('/')) return target.TrimStart('/');
        var parts = new List<string>(folder.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (string part in target.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (part != ".") parts.Add(part);
        }
        return string.Join('/', parts);
    }

    private static List<string> ReadSharedStrings(ZipArchive zip, string path, ByteBudget budget, int maxCellLength)
    {
        var strings = new List<string>();
        using var xml = Open(zip, path, budget);
        if (xml is null) return strings;

        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "si")
            {
                strings.Add(ReadRichText(xml, maxCellLength));
            }
        }
        return strings;
    }

    /// <summary>
    /// Text of an &lt;si&gt; or &lt;is&gt; element: plain &lt;t&gt; or rich text runs, without the
    /// phonetic hints (&lt;rPh&gt;) Japanese files carry. Reads the element through
    /// a subtree reader, so the outer reader is left on its end tag.
    /// </summary>
    private static string ReadRichText(XmlReader xml, int maxCellLength)
    {
        var text = new StringBuilder();
        using XmlReader sub = xml.ReadSubtree();
        sub.Read();
        while (!sub.EOF)
        {
            if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "rPh") { sub.Skip(); continue; }
            if (sub.NodeType == XmlNodeType.Element && sub.LocalName == "t")
            {
                // Moves past </t> by itself.
                text.Append(sub.ReadElementContentAsString());
                if (text.Length > maxCellLength) throw new ImportLimitException(ImportLimit.CellLength);
                continue;
            }
            sub.Read();
        }
        return text.ToString();
    }

    private static List<RawRow> ReadSheet(ZipArchive zip, string path, List<string> sharedStrings, ByteBudget budget, int maxCellLength, int maxRows)
    {
        var rows = new List<RawRow>();
        using var xml = Open(zip, path, budget) ?? throw new ImportLimitException(ImportLimit.InvalidFile);

        int lastRow = 0;
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "row") continue;

            int rowNumber = int.TryParse(xml.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out int r) ? r : lastRow + 1;
            lastRow = rowNumber;

            var cells = new List<Cell>();
            using (XmlReader row = xml.ReadSubtree())
            {
                int nextColumn = 0;
                while (row.Read())
                {
                    if (row.NodeType != XmlNodeType.Element || row.LocalName != "c") continue;

                    int column = ColumnIndex(row.GetAttribute("r")) ?? nextColumn;
                    if (column >= MaxColumns) throw new ImportLimitException(ImportLimit.InvalidFile);
                    nextColumn = column + 1;

                    Cell cell = ReadCell(row, sharedStrings, maxCellLength);
                    while (cells.Count < column) cells.Add(default);
                    if (column < cells.Count) cells[column] = cell;
                    else cells.Add(cell);
                }
            }

            if (cells.Count == 0 || cells.All(c => c.IsEmpty)) continue;
            rows.Add(new RawRow(rowNumber, cells.ToArray()));
            // Header plus maxRows data rows: one more means the file is over the limit.
            if (rows.Count > maxRows + 1) throw new ImportLimitException(ImportLimit.TooManyRows);
        }
        return rows;
    }

    private static Cell ReadCell(XmlReader xml, List<string> sharedStrings, int maxCellLength)
    {
        string type = xml.GetAttribute("t") ?? "n";
        string? value = null;
        string? inline = null;

        using (XmlReader cell = xml.ReadSubtree())
        {
            cell.Read();
            while (!cell.EOF)
            {
                if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "v")
                {
                    value = cell.ReadElementContentAsString();
                    if (value.Length > maxCellLength) throw new ImportLimitException(ImportLimit.CellLength);
                    continue;
                }
                if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "is")
                {
                    inline = ReadRichText(cell, maxCellLength);
                    cell.Read();
                    continue;
                }
                // A formula's text (<f>) is never used: only its cached result in <v>.
                if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "f") { cell.Skip(); continue; }
                cell.Read();
            }
        }

        return type switch
        {
            "s" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < sharedStrings.Count
                ? new Cell(sharedStrings[index])
                : value is null ? default : throw new ImportLimitException(ImportLimit.InvalidFile),
            "inlineStr" => new Cell(inline ?? value),
            "b" => new Cell(value == "1" ? "true" : value == "0" ? "false" : value),
            // Error cells (#N/A, #DIV/0!) carry no value.
            "e" => default,
            "str" => new Cell(value),
            _ => new Cell(value, IsNumber: value is not null)
        };
    }

    /// <summary>"C12" → 2; null when the reference is missing or malformed.</summary>
    internal static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        int index = 0;
        int letters = 0;
        foreach (char c in reference)
        {
            if (c is >= 'A' and <= 'Z') { index = index * 26 + (c - 'A' + 1); letters++; }
            else break;
            if (letters > 3) return null;
        }
        return letters == 0 ? null : index - 1;
    }

    private static XmlReader? Open(ZipArchive zip, string path, ByteBudget budget)
    {
        ZipArchiveEntry? entry = zip.GetEntry(path);
        if (entry is null) return null;
        var stream = new LimitedStream(entry.Open(), budget);
        return XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            CloseInput = true,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        });
    }

    /// <summary>Bytes still allowed to be inflated, shared by every part read from one file.</summary>
    private sealed class ByteBudget(long bytes)
    {
        public long Remaining { get; private set; } = bytes;

        public void Spend(int count)
        {
            Remaining -= count;
            if (Remaining < 0) throw new ImportLimitException(ImportLimit.FileSize);
        }
    }

    /// <summary>A read-only stream that charges every byte it returns against a <see cref="ByteBudget"/>.</summary>
    private sealed class LimitedStream(Stream inner, ByteBudget budget) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            budget.Spend(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer);
            budget.Spend(read);
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
