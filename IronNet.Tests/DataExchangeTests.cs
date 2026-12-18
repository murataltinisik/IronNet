using System.Globalization;
using System.IO.Compression;
using System.Text;
using IronNet.DataExchange;
using IronNet.DataExchange.Internal;
using IronNet.Localization;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public enum Stock { InStock, OutOfStock }

public class ProductRow
{
    [ExchangeColumn(Header = "Products.Name", Order = 1, Required = true)]
    public string Name { get; set; } = "";

    [ExchangeColumn(Order = 2)]
    public decimal Price { get; set; }

    public int Quantity { get; set; }
    public bool Active { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public Stock Status { get; set; }
    public Guid Code { get; set; }
    public double Ratio { get; set; }
    public long Barcode { get; set; }

    [ExchangeIgnore]
    public string Secret { get; set; } = "hidden";

    public List<string> Tags { get; set; } = [];
}

public sealed class DataExchangeTests : IDisposable
{
    private readonly string _lang = Directory.CreateTempSubdirectory("ironnet-exchange").FullName;

    private static ProductRow[] Sample() =>
    [
        new()
        {
            Name = "Kalem, \"kırmızı\"\nçok satırlı", Price = 12.5m, Quantity = 3, Active = true,
            CreatedAt = new DateTime(2026, 3, 4, 10, 30, 15), ReleaseDate = new DateOnly(2026, 5, 1),
            Status = Stock.OutOfStock, Code = Guid.Parse("8d5f6c1e-63a8-4d7a-9a3c-6f9b4f8f2a11"), Ratio = 0.1 + 0.2,
            Barcode = 1234567890123456789
        },
        new() { Name = "  boşluklu  ", Price = -3m, CreatedAt = new DateTime(2026, 1, 1) }
    ];

    private (DataExporter Exporter, DataImporter Importer) Create(DataExchangeOptions? options = null, bool localized = false)
    {
        var wrapped = Options.Create(options ?? new DataExchangeOptions());
        LocalizationService[] localization = [];
        if (localized)
        {
            File.WriteAllText(Path.Combine(_lang, "tr.json"), """{ "Products": { "Name": "Ürün adı" }, "Exceptions": { "Import": { "Required": "'{0}' boş olamaz." } } }""");
            File.WriteAllText(Path.Combine(_lang, "en.json"), """{ "Products": { "Name": "Product name" } }""");
            var service = new LocalizationService(Options.Create(new LocalizationOptions { LanguageFilesPath = _lang, DefaultLanguage = "tr" }));
            localization = [service];
        }
        return (new DataExporter(wrapped, localization), new DataImporter(wrapped, localization));
    }

    private static async Task<byte[]> Export<T>(DataExporter exporter, IEnumerable<T> rows, DataFormat format)
    {
        using var stream = new MemoryStream();
        await exporter.ExportAsync(rows, format, stream);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(DataFormat.Csv)]
    [InlineData(DataFormat.Xlsx)]
    public async Task Round_trip_keeps_every_value(DataFormat format)
    {
        var (exporter, importer) = Create();
        byte[] file = await Export(exporter, Sample(), format);

        var result = await importer.ImportAsync<ProductRow>(new MemoryStream(file), format);

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Equal(2, result.Rows.Count);
        Assert.Equal([2, 3], result.Rows.Select(r => r.RowNumber));

        ProductRow first = result.Rows[0].Item, expected = Sample()[0];
        Assert.Equal(expected.Name, first.Name);
        Assert.Equal(expected.Price, first.Price);
        Assert.Equal(expected.Quantity, first.Quantity);
        Assert.True(first.Active);
        Assert.Equal(expected.CreatedAt, first.CreatedAt);
        Assert.Equal(expected.ReleaseDate, first.ReleaseDate);
        Assert.Equal(Stock.OutOfStock, first.Status);
        Assert.Equal(expected.Code, first.Code);
        Assert.Equal(expected.Ratio, first.Ratio);
        // Beyond Excel's 15 digits: written as text so not a digit is lost.
        Assert.Equal(expected.Barcode, first.Barcode);
        Assert.Equal("hidden", first.Secret);

        Assert.Equal("  boşluklu  ", result.Rows[1].Item.Name);
        Assert.Equal(-3m, result.Rows[1].Item.Price);
        Assert.Null(result.Rows[1].Item.ReleaseDate);
    }

    [Fact]
    public async Task Csv_has_ordered_headers_without_ignored_or_complex_columns()
    {
        var (exporter, _) = Create(new DataExchangeOptions { WriteBom = false });
        string csv = Encoding.UTF8.GetString(await Export(exporter, Sample(), DataFormat.Csv));

        string header = csv[..csv.IndexOf("\r\n", StringComparison.Ordinal)];
        Assert.Equal("Products.Name,Price,Quantity,Active,CreatedAt,ReleaseDate,Status,Code,Ratio,Barcode", header);
        Assert.Contains("\"Kalem, \"\"kırmızı\"\"\nçok satırlı\"", csv);
        Assert.Contains(",2026-03-04 10:30:15,2026-05-01,OutOfStock,", csv);
    }

    [Fact]
    public async Task Csv_writes_a_bom_for_excel()
    {
        var (exporter, _) = Create();
        byte[] file = await Export(exporter, Sample(), DataFormat.Csv);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, file[..3]);
    }

    public class Note
    {
        public string Text { get; set; } = "";
        public int Amount { get; set; }
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\",\"x\")")]
    [InlineData("+cmd|' /C calc'!A0")]
    [InlineData("-2+3")]
    [InlineData("@SUM(1,2)")]
    [InlineData("\tTAB")]
    public async Task Csv_neutralises_formulas_and_reads_them_back(string formula)
    {
        var (exporter, importer) = Create(new DataExchangeOptions { WriteBom = false });
        byte[] file = await Export(exporter, [new Note { Text = formula, Amount = -5 }], DataFormat.Csv);
        string csv = Encoding.UTF8.GetString(file);

        string cell = csv.Split("\r\n")[1];
        Assert.StartsWith(cell.StartsWith('"') ? "\"'" : "'", cell);
        // A negative number is a number, not a formula.
        Assert.EndsWith(",-5", cell);

        var result = await importer.ImportAsync<Note>(new MemoryStream(file), DataFormat.Csv);
        Assert.Equal(formula, result.Rows.Single().Item.Text);
        Assert.Equal(-5, result.Rows.Single().Item.Amount);
    }

    [Fact]
    public async Task Formula_escaping_can_be_turned_off()
    {
        var (exporter, _) = Create(new DataExchangeOptions { WriteBom = false, EscapeFormulas = false });
        string csv = Encoding.UTF8.GetString(await Export(exporter, [new Note { Text = "=1+1" }], DataFormat.Csv));
        Assert.StartsWith("=1+1,", csv.Split("\r\n")[1]);
    }

    [Fact]
    public async Task Xlsx_never_contains_formulas_and_is_a_valid_package()
    {
        var (exporter, _) = Create();
        byte[] file = await Export(exporter, [new Note { Text = "=1+1" }], DataFormat.Xlsx);

        using var zip = new ZipArchive(new MemoryStream(file));
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
        string sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
        Assert.DoesNotContain("<f>", sheet);
        Assert.Contains("t=\"inlineStr\"", sheet);
        Assert.Contains("=1+1", sheet);
    }

    [Fact]
    public async Task Xlsx_drops_characters_xml_cannot_hold()
    {
        var (exporter, importer) = Create();
        byte[] file = await Export(exporter, [new Note { Text = "a\u0001b\u0008c 😀" }], DataFormat.Xlsx);
        var result = await importer.ImportAsync<Note>(new MemoryStream(file), DataFormat.Xlsx);
        Assert.Equal("abc 😀", result.Rows.Single().Item.Text);
    }

    [Fact]
    public async Task Cell_errors_are_collected_with_row_numbers()
    {
        var (_, importer) = Create();
        string csv = "Products.Name,Price,Quantity,Active,Status,Unknown\r\n"
                     + "Pen,1.5,2,yes,InStock,x\r\n"
                     + ",abc,2.5,maybe,99\r\n"
                     + "\r\n"
                     + "Book,3,1,0,outofstock\r\n";

        var result = await importer.ImportAsync<ProductRow>(new MemoryStream(Encoding.UTF8.GetBytes(csv)), DataFormat.Csv);

        Assert.Equal(["Pen", "Book"], result.Items.Select(i => i.Name));
        Assert.Equal(Stock.OutOfStock, result.Rows[1].Item.Status);
        Assert.True(result.Rows[0].Item.Active);
        Assert.False(result.IsValid);
        Assert.All(result.Errors, e => Assert.Equal(3, e.RowNumber));
        // Required name, non-number price, fractional quantity, unknown word, undefined enum number.
        Assert.Equal(["Products.Name", "Price", "Quantity", "Active", "Status"], result.Errors.Select(e => e.Column));
        Assert.Contains("'abc'", result.Errors[1].Message);
    }

    [Fact]
    public async Task Missing_required_column_is_one_header_error()
    {
        var (_, importer) = Create();
        var result = await importer.ImportAsync<ProductRow>(new MemoryStream("Price\n1\n2\n"u8.ToArray()), DataFormat.Csv);
        Assert.Empty(result.Rows);
        Assert.Equal(1, Assert.Single(result.Errors).RowNumber);
    }

    [Fact]
    public async Task Semicolon_files_from_a_decimal_comma_locale_are_read()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            var (_, importer) = Create();
            string csv = "Products.Name;Price;CreatedAt\r\nKalem;1,5;04.03.2026\r\nSilgi;2.25;2026-03-05\r\n";
            var result = await importer.ImportAsync<ProductRow>(new MemoryStream(Encoding.UTF8.GetBytes(csv)), DataFormat.Csv);

            Assert.True(result.IsValid, string.Join("; ", result.Errors));
            Assert.Equal([1.5m, 2.25m], result.Items.Select(i => i.Price));
            Assert.Equal([new DateTime(2026, 3, 4), new DateTime(2026, 3, 5)], result.Items.Select(i => i.CreatedAt));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task Headers_are_translated_and_accepted_in_any_form()
    {
        var (exporter, importer) = Create(localized: true);
        string csv = Encoding.UTF8.GetString(await Export(exporter, Sample(), DataFormat.Csv));
        Assert.StartsWith("\uFEFFÜrün adı,Price", csv);

        foreach (string header in new[] { "ürün adı", "Products.Name", "name" })
        {
            var result = await importer.ImportAsync<ProductRow>(new MemoryStream(Encoding.UTF8.GetBytes($"{header}\r\nKalem\r\n")), DataFormat.Csv);
            Assert.Equal("Kalem", result.Rows.Single().Item.Name);
        }

        var empty = await importer.ImportAsync<ProductRow>(new MemoryStream("Ürün adı,Price\r\n,1\r\n"u8.ToArray()), DataFormat.Csv);
        Assert.Equal("'Ürün adı' boş olamaz.", Assert.Single(empty.Errors).Message);
    }

    [Fact]
    public async Task Too_many_rows_is_refused()
    {
        var (_, importer) = Create(new DataExchangeOptions { MaxRows = 2 });
        byte[] csv = "Name\na\nb\nc\n"u8.ToArray();
        await Assert.ThrowsAsync<ImportException>(() => importer.ImportAsync<ProductRow>(new MemoryStream(csv), DataFormat.Csv));

        var (exporter, _) = Create();
        byte[] xlsx = await Export(exporter, Enumerable.Range(0, 3).Select(i => new Note { Text = "n" + i }), DataFormat.Xlsx);
        await Assert.ThrowsAsync<ImportException>(() => importer.ImportAsync<Note>(new MemoryStream(xlsx), DataFormat.Xlsx));
    }

    [Fact]
    public async Task Error_list_stops_at_the_limit()
    {
        var (_, importer) = Create(new DataExchangeOptions { MaxErrors = 3 });
        string csv = "Text,Amount\n" + string.Concat(Enumerable.Range(0, 10).Select(_ => "x,abc\n"));
        var result = await importer.ImportAsync<Note>(new MemoryStream(Encoding.UTF8.GetBytes(csv)), DataFormat.Csv);
        Assert.Equal(3, result.Errors.Count);
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task Oversized_csv_is_refused_while_reading()
    {
        var (_, importer) = Create(new DataExchangeOptions { MaxFileBytes = 100 });
        byte[] csv = Encoding.UTF8.GetBytes("Text\n" + new string('x', 1000));
        await Assert.ThrowsAsync<ImportException>(() => importer.ImportAsync<Note>(new MemoryStream(csv), DataFormat.Csv));
    }

    [Fact]
    public async Task Unterminated_quote_is_an_invalid_file()
    {
        var (_, importer) = Create();
        await Assert.ThrowsAsync<ImportException>(() => importer.ImportAsync<Note>(new MemoryStream("Text\n\"open"u8.ToArray()), DataFormat.Csv));
    }

    [Fact]
    public async Task Zip_bomb_is_stopped_by_the_inflated_size_limit()
    {
        // 20 MB of spaces compress to a few KB.
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("xl/workbook.xml").Open()))
                writer.Write("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheets/></workbook>""");
            using (var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open()))
            {
                writer.Write("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
                writer.Write(new string(' ', 20 * 1024 * 1024));
                writer.Write("</sheetData></worksheet>");
            }
        }
        Assert.True(file.Length < 1024 * 1024);
        file.Position = 0;

        var (_, importer) = Create(new DataExchangeOptions { MaxFileBytes = 2 * 1024 * 1024 });
        await Assert.ThrowsAsync<ImportException>(() => importer.ImportAsync<Note>(file, DataFormat.Xlsx));
    }

    [Fact]
    public async Task Not_a_spreadsheet_is_an_invalid_file()
    {
        var (_, importer) = Create();
        await Assert.ThrowsAsync<ImportException>(() => importer.ImportAsync<Note>(new MemoryStream("plain text"u8.ToArray()), DataFormat.Xlsx));
    }

    [Fact]
    public async Task Excel_files_with_shared_strings_dates_and_gaps_are_read()
    {
        // The layout Excel itself saves: shared strings, rich text, a skipped
        // column, a date as a day number, a formula with its cached value.
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(xml);
            }

            Part("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="/xl/workbook.xml"/></Relationships>""");
            Part("xl/workbook.xml", """<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Products" sheetId="7" r:id="rId3"/></sheets></workbook>""");
            Part("xl/_rels/workbook.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/products.xml"/><Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/></Relationships>""");
            Part("xl/sharedStrings.xml", """<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>Name</t></si><si><t>Price</t></si><si><t>CreatedAt</t></si><si><r><t>Kal</t></r><r><rPr><b/></rPr><t xml:space="preserve">em </t></r><rPh><t>x</t></rPh></si><si><t>Active</t></si></sst>""");
            Part("xl/worksheets/products.xml", """<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="D1" t="s"><v>2</v></c><c r="E1" t="s"><v>4</v></c></row><row r="4"><c r="A4" t="s"><v>3</v></c><c r="B4"><f>1+1.5</f><v>2.5</v></c><c r="D4" s="1"><v>46085</v></c><c r="E4" t="b"><v>1</v></c></row></sheetData></worksheet>""");
        }
        file.Position = 0;

        var (_, importer) = Create();
        var result = await importer.ImportAsync<ProductRow>(file, DataFormat.Xlsx);

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        ImportRow<ProductRow> row = Assert.Single(result.Rows);
        Assert.Equal(4, row.RowNumber);
        Assert.Equal("Kalem ", row.Item.Name);
        Assert.Equal(2.5m, row.Item.Price);
        Assert.Equal(new DateTime(2026, 3, 4), row.Item.CreatedAt);
        Assert.True(row.Item.Active);
    }

    [Fact]
    public async Task Export_file_names_and_empty_templates()
    {
        var (exporter, importer) = Create();
        ExportFile file = await exporter.ExportFileAsync(Array.Empty<ProductRow>(), DataFormat.Xlsx, "products");

        Assert.Equal("products.xlsx", file.FileName);
        Assert.Equal(DataFormats.ContentType(DataFormat.Xlsx), file.ContentType);
        var result = await importer.ImportAsync<ProductRow>(new MemoryStream(file.Content), DataFormat.Xlsx);
        Assert.True(result.IsValid);
        Assert.Empty(result.Rows);

        Assert.True(DataFormats.TryFromFileName("Liste.XLSX", out var format));
        Assert.Equal(DataFormat.Xlsx, format);
        Assert.False(DataFormats.TryFromFileName("old.xls", out _));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(16383, "XFD")]
    public void Column_names_round_trip(int index, string name)
    {
        Assert.Equal(name, Xlsx.ColumnName(index));
        Assert.Equal(index, Xlsx.ColumnIndex(name + "12"));
    }

    public void Dispose() => Directory.Delete(_lang, recursive: true);
}
