using System.Diagnostics;
using System.Text;
using IronNet.Documents;
using IronNet.EInvoice;
using Xunit;

namespace IronNet.Tests;

using EInvoiceModel = IronNet.EInvoice;

public class DocumentTests
{
    /// <summary>The text of a PDF through poppler's pdftotext, or null where it is not installed.</summary>
    private static string? TextOf(byte[] pdf)
    {
        string path = Path.Combine(Path.GetTempPath(), $"ironnet-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            var start = new ProcessStartInfo("pdftotext", ["-layout", "-enc", "UTF-8", path, "-"])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            using var process = Process.Start(start)!;
            string text = process.StandardOutput.ReadToEnd();
            process.WaitForExit(10_000);
            return process.ExitCode == 0 ? text : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static int PageCount(byte[] pdf)
        => System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page[^s]").Count;

    [Fact]
    public void Renders_a_small_pdf_with_turkish_text()
    {
        var pdf = new PdfDocument { Title = "Deneme" }
            .Add(new Heading("Şirket Raporu"))
            .Add(new Paragraph("Ğüşiöç İIı ₺1.234,56 — çalışma"))
            .ToPdf();

        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        // The fonts are cut down to the glyphs used; the full DejaVu fonts alone are over 1 MB.
        Assert.True(pdf.Length < 80_000, $"{pdf.Length} bytes");
        if (TextOf(pdf) is { } text)
        {
            Assert.Contains("Şirket Raporu", text);
            Assert.Contains("Ğüşiöç İIı ₺1.234,56", text);
        }
    }

    [Fact]
    public void Long_tables_break_across_pages_and_repeat_the_header()
    {
        var table = new Table(["Ürün", "Adet", "Tutar"]);
        for (int i = 1; i <= 120; i++) table.Row($"Kalem {i}", i.ToString(), $"{i * 10},00");
        var pdf = new PdfDocument { Footer = new PageFooter(Left: "IronNet") }.Add(table).ToPdf();

        int pages = PageCount(pdf);
        Assert.True(pages >= 3, $"{pages} pages");
        if (TextOf(pdf) is { } text)
        {
            Assert.Contains("Kalem 120", text);
            // Header on every page, and the page numbers in the footer.
            Assert.Equal(pages, text.Split("Ürün").Length - 1);
            Assert.Contains($"1 / {pages}", text);
            Assert.Contains($"{pages} / {pages}", text);
        }
    }

    [Fact]
    public void Long_words_wrap_inside_narrow_columns()
    {
        var pdf = new PdfDocument()
            .Add(new Columns((1, new Paragraph(new string('A', 400))), (1, new QrCode("https://ironnet.dev"))))
            .Add(new Box(new KeyValues([("Anahtar", "Değer"), ("Boş", null)])))
            .Add(new Rule())
            .Add(new PageBreak())
            .Add(new Paragraph("Son sayfa"))
            .ToPdf();
        Assert.Equal(2, PageCount(pdf));
    }

    [Fact]
    public void Subsetting_keeps_the_used_glyphs_only()
    {
        var full = PdfFonts.Default;
        var small = new PdfDocument().Add(new Paragraph("abc")).ToPdf();
        var more = new PdfDocument().Add(new Paragraph("abcdefghijklmnopqrstuvwxyzĞÜŞİÖÇğüşıöç0123456789")).ToPdf();
        Assert.True(small.Length < more.Length);
        Assert.True(more.Length < full.Regular.Length / 10);
    }

    private static readonly InvoiceParty Seller = new()
    {
        TaxNumber = "1234567890", Name = "IronNet Yazılım A.Ş.", TaxOffice = "Kadıköy", Street = "Bağdat Cad.", BuildingNumber = "10",
        District = "Kadıköy", City = "İstanbul", PostalCode = "34710"
    };

    private static EInvoiceModel.Invoice Invoice(InvoiceProfile profile = InvoiceProfile.Archive) => new()
    {
        Number = "IRN2026000000001",
        Uuid = Guid.Parse("3f2b8c5e-1a2b-4c3d-9e8f-0a1b2c3d4e5f"),
        IssueDate = new DateOnly(2026, 12, 18),
        Profile = profile,
        Seller = Seller,
        Buyer = new InvoiceParty { TaxNumber = "10000000146", FirstName = "Ayşe", LastName = "Yılmaz", District = "Konak", City = "İzmir" },
        Lines =
        [
            new EInvoiceModel.InvoiceLine { Name = "Yazılım lisansı", Quantity = 2, UnitPrice = 500, VatRate = 20, DiscountPercent = 10 },
            new EInvoiceModel.InvoiceLine { Name = "Kitap", Description = "Ciltli", Quantity = 3, UnitPrice = 33.333m, VatRate = 10 }
        ]
    };

    [Fact]
    public void Invoice_pdf_prints_the_totals_and_amount_in_words()
    {
        var invoice = Invoice();
        var pdf = InvoicePdf.Create(invoice, new InvoicePdfOptions { BankAccounts = [new BankAccount("Ziraat Bankası", "TR00 0001 0000 0000 0000 0000 01")] });
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        Assert.True(pdf.Length < 120_000, $"{pdf.Length} bytes");

        var text = TextOf(pdf);
        if (text is null) return;
        Assert.Contains("e-Arşiv Fatura", text);
        Assert.Contains("IRN2026000000001", text);
        Assert.Contains("3f2b8c5e-1a2b-4c3d-9e8f-0a1b2c3d4e5f", text);
        Assert.Contains("AyşeYılmaz", text.Replace(" ", ""));
        Assert.Contains("1.100,00 TL", text);      // mal/hizmet toplamı, before the discount
        Assert.Contains("1.190,00 TL", text);      // 900 + 180 + 100 + 10
        // pdftotext puts stray spaces into bold runs.
        Assert.Contains("YALNIZBİNYÜZDOKSANTÜRKLİRASI", text.Replace(" ", ""));
        Assert.Contains("Ziraat Bankası", text);
    }

    [Fact]
    public void Qr_payload_follows_gib()
    {
        var invoice = Invoice(InvoiceProfile.Basic);
        string json = InvoicePdf.QrJson(invoice, InvoiceTotals.Of(invoice));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("1234567890", root.GetProperty("vkntckn").GetString());
        Assert.Equal("TEMELFATURA", root.GetProperty("senaryo").GetString());
        Assert.Equal("SATIS", root.GetProperty("tip").GetString());
        Assert.Equal("2026-12-18", root.GetProperty("tarih").GetString());
        Assert.Equal("900.00", root.GetProperty("kdvmatrah(20)").GetString());
        Assert.Equal("10.00", root.GetProperty("hesaplanankdv(10)").GetString());
        Assert.Equal("1190.00", root.GetProperty("odenecek").GetString());
    }
}
