using System.Globalization;
using System.Text.Json;
using IronNet.EInvoice;
using IronNet.Turkiye;
using SkiaSharp;

namespace IronNet.Documents;

/// <summary>A bank account printed under the totals.</summary>
public sealed record BankAccount(string Bank, string Iban, string? Branch = null, string? Currency = null);

public sealed class InvoicePdfOptions
{
    /// <summary>PNG or JPEG printed at the top left.</summary>
    public byte[]? Logo { get; init; }
    public float LogoWidth { get; init; } = 110;
    public IReadOnlyList<BankAccount> BankAccounts { get; init; } = [];
    /// <summary>Printed instead of the default title (e-Fatura / e-Arşiv Fatura).</summary>
    public string? Title { get; init; }
    /// <summary>The GİB QR code (on by default; GİB's viewers print it).</summary>
    public bool QrCode { get; init; } = true;
    /// <summary>Extra lines under the notes, e.g. "Bu fatura … tarafından elektronik ortamda oluşturulmuştur."</summary>
    public IReadOnlyList<string> Footnotes { get; init; } = [];
    public SKColor AccentColor { get; init; } = new(0x1F, 0x3A, 0x5F);
    public PdfFonts? Fonts { get; init; }
}

/// <summary>
/// The printable view of an <see cref="Invoice"/>: the layout GİB's own e-Fatura / e-Arşiv viewers use
/// (parties, ETTN, lines, VAT per rate, withholdings, the amount in words and the QR code). It is the copy
/// given to a buyer who is not an e-Fatura user; the legal document is still the signed UBL.
/// </summary>
public static class InvoicePdf
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static byte[] Create(Invoice invoice, InvoicePdfOptions? options = null) => Document(invoice, options).ToPdf();

    /// <summary>The document before rendering, to add blocks of your own.</summary>
    public static PdfDocument Document(Invoice invoice, InvoicePdfOptions? options = null)
    {
        options ??= new InvoicePdfOptions();
        var totals = InvoiceTotals.Of(invoice);
        string currency = invoice.Currency;
        string M(decimal value) => Money(value, currency);

        var doc = new PdfDocument
        {
            Title = $"{invoice.Number} {invoice.Seller.DisplayName}",
            Author = invoice.Seller.DisplayName,
            Subject = TitleOf(invoice, options),
            Margins = new Spacing(32),
            FontSize = 8.5f,
            Footer = new PageFooter(Left: $"ETTN: {invoice.Uuid}")
        };
        if (options.Fonts is not null) doc.Fonts = options.Fonts;

        // Top: logo + seller on the left, title and QR on the right.
        var seller = new Stack(Party(invoice.Seller, bold: true));
        Block left = options.Logo is { } logo
            ? new Stack(new Image(logo, options.LogoWidth) { SpaceAfter = 6 }, seller)
            : seller;
        var right = new Stack(
            new Paragraph(TitleOf(invoice, options), new TextStyle { Size = 15, Bold = true, Color = options.AccentColor }) { Align = Align.Right },
            options.QrCode ? new QrCode(QrJson(invoice, totals), 92) { Align = Align.Right, SpaceAfter = 0 } : new Spacer(0) { SpaceAfter = 0 });
        doc.Add(new Columns((1.4f, left), (1f, right)) { SpaceAfter = 10 });
        doc.Add(new Rule { Color = options.AccentColor, Thickness = 1 });

        // Buyer and the invoice's identity.
        var buyer = new Box(new Stack(new Paragraph("SAYIN", TextStyle.Strong) { SpaceAfter = 2 }, Party(invoice.Buyer, bold: true)));
        var identity = new Box(new KeyValues(Identity(invoice)) { KeyWidth = 0.36f });
        doc.Add(new Columns((1.1f, buyer), (1.1f, identity)) { SpaceAfter = 10 });

        // Lines.
        bool discounts = totals.Discounts != 0;
        bool withholding = totals.Withholdings.Count > 0;
        var columns = new List<TableColumn>
        {
            new("Sıra", 26, Align.Right, Fixed: true),
            new("Mal / Hizmet", 3),
            new("Miktar", 1.1f, Align.Right),
            new("Birim Fiyat", 1.2f, Align.Right)
        };
        if (discounts) columns.Add(new("İskonto", 1f, Align.Right));
        columns.Add(new("KDV %", 0.7f, Align.Right));
        columns.Add(new("KDV Tutarı", 1.1f, Align.Right));
        if (withholding) columns.Add(new("Tevkifat", 1f, Align.Right));
        columns.Add(new("Tutar", 1.3f, Align.Right));

        var table = new Table(columns) { FontSize = 7.8f, SpaceAfter = 8 };
        for (int i = 0; i < invoice.Lines.Count; i++)
        {
            var line = invoice.Lines[i];
            var t = totals.Lines[i];
            string name = line.Description is { Length: > 0 } d ? $"{line.Name}\n{d}" : line.Name;
            var cells = new List<string?>
            {
                (i + 1).ToString(Tr), name,
                $"{line.Quantity.ToString("#,0.###", Tr)} {UnitName(line.UnitCode)}",
                M(line.UnitPrice)
            };
            if (discounts) cells.Add(t.Discount == 0 ? "" : M(t.Discount));
            cells.Add(Percent(line.VatRate));
            cells.Add(M(t.Vat));
            if (withholding) cells.Add(line.Withholding is { } w ? $"{w.Code} ({Percent(w.Percent)})" : "");
            cells.Add(M(t.Net));
            table.Row(cells.ToArray());
        }
        doc.Add(table);

        // Totals on the right; notes and accounts on the left.
        var sums = new List<(string, string?)> { ("Mal / Hizmet Toplam Tutarı", M(totals.LineExtension)) };
        if (discounts) sums.Add(("Toplam İskonto", M(totals.Discounts)));
        foreach (var vat in totals.Vat)
        {
            sums.Add(($"KDV Matrahı (%{vat.Rate.ToString("0.##", Tr)})", M(vat.Taxable)));
            sums.Add(($"Hesaplanan KDV (%{vat.Rate.ToString("0.##", Tr)})", M(vat.Vat)));
        }
        foreach (var w in totals.Withholdings)
            sums.Add(($"Tevkifat {w.Code} (%{w.Percent.ToString("0.##", Tr)})", M(w.Withheld)));
        sums.Add(("Vergiler Dahil Toplam Tutar", M(totals.TaxInclusive)));
        sums.Add(("Ödenecek Tutar", M(totals.Payable)));
        var totalsBox = new Box(new KeyValues(sums) { KeyWidth = 0.6f, ValueAlign = Align.Right }) { Background = new SKColor(0xF6, 0xF7, 0xF9) };

        var notes = new List<Block> { new Paragraph(TurkishNumberWords.InvoiceLine(totals.Payable, currency), TextStyle.Strong) };
        foreach (var exemption in totals.Vat.Where(v => v.ExemptionCode is not null))
            notes.Add(new Paragraph($"KDV istisnası: {exemption.ExemptionCode} {exemption.ExemptionReason}".TrimEnd()) { SpaceAfter = 2 });
        if (invoice.ExchangeRate is { } rate && currency != "TRY")
            notes.Add(new Paragraph($"Döviz kuru: 1 {currency} = {rate.ToString("#,0.0000", Tr)} TL") { SpaceAfter = 2 });
        foreach (var note in invoice.Notes) notes.Add(new Paragraph(note) { SpaceAfter = 2 });
        if (invoice.PaymentNote is { Length: > 0 } payment) notes.Add(new Paragraph(payment) { SpaceAfter = 2 });
        if (options.BankAccounts.Count > 0)
        {
            notes.Add(new Spacer(4));
            notes.Add(new Paragraph("Banka Hesapları", TextStyle.Strong) { SpaceAfter = 2 });
            foreach (var account in options.BankAccounts)
                notes.Add(new Paragraph(string.Join(" · ", new[] { account.Bank, account.Branch, account.Iban, account.Currency }.Where(s => !string.IsNullOrEmpty(s)))) { SpaceAfter = 2 });
        }
        doc.Add(new Columns((1.2f, new Stack(notes.ToArray())), (1f, totalsBox)) { SpaceAfter = 10 });

        foreach (var footnote in options.Footnotes) doc.Add(new Paragraph(footnote, TextStyle.Small) { SpaceAfter = 2 });
        return doc;
    }

    private static string TitleOf(Invoice invoice, InvoicePdfOptions options)
        => options.Title ?? (invoice.Profile == InvoiceProfile.Archive ? "e-Arşiv Fatura" : "e-Fatura");

    private static Block Party(InvoiceParty party, bool bold)
    {
        var lines = new List<Block> { new Paragraph(party.DisplayName, bold ? TextStyle.Strong : TextStyle.Normal) { SpaceAfter = 2 } };
        string address = string.Join(" ", new[] { party.Street, party.BuildingNumber }.Where(s => !string.IsNullOrEmpty(s)));
        string place = string.Join(" ", new[] { party.PostalCode, $"{party.District} / {party.City}" }.Where(s => !string.IsNullOrEmpty(s)));
        foreach (var text in new[] { address, place })
            if (text.Length > 0) lines.Add(new Paragraph(text) { SpaceAfter = 1 });
        var details = new List<(string, string?)>
        {
            ("Vergi Dairesi", party.TaxOffice),
            (party.Scheme, party.TaxNumber),
            ("MERSİS No", party.MersisNumber),
            ("Ticaret Sicil No", party.TradeRegistryNumber),
            ("Tel", party.Phone),
            ("E-posta", party.Email),
            ("Web", party.Website)
        };
        lines.Add(new KeyValues(details) { KeyWidth = 0.32f, SpaceAfter = 0 });
        return new Stack(lines.ToArray()) { SpaceAfter = 0 };
    }

    private static IEnumerable<(string, string?)> Identity(Invoice invoice)
    {
        yield return ("Özelleştirme No", "TR1.2");
        yield return ("Senaryo", ProfileId(invoice.Profile));
        yield return ("Fatura Tipi", TypeCode(invoice.Type));
        yield return ("Fatura No", invoice.Number);
        yield return ("Fatura Tarihi", invoice.IssueDate.ToString("dd-MM-yyyy", Tr));
        yield return ("Düzenlenme Saati", invoice.IssueTime.ToString("HH:mm", Tr));
        if (invoice.OrderNumber is not null)
            yield return ("Sipariş", invoice.OrderDate is { } d ? $"{invoice.OrderNumber} / {d.ToString("dd-MM-yyyy", Tr)}" : invoice.OrderNumber);
        if (invoice.ReturnOf is { } ret)
            yield return ("İade Edilen Fatura", $"{ret.Number} / {ret.Date.ToString("dd-MM-yyyy", Tr)}");
        if (invoice.Profile == InvoiceProfile.Archive)
            yield return ("Gönderim Şekli", invoice.SentElectronically ? "ELEKTRONİK" : "KAĞIT");
        yield return ("ETTN", invoice.Uuid.ToString());
    }

    /// <summary>The JSON GİB's viewers put in the QR code; a reader app shows the invoice's key data from it.</summary>
    internal static string QrJson(Invoice invoice, InvoiceTotals totals)
    {
        static string N(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
        var data = new Dictionary<string, string>
        {
            ["vkntckn"] = invoice.Seller.TaxNumber,
            ["avkntckn"] = invoice.Buyer.TaxNumber,
            ["senaryo"] = ProfileId(invoice.Profile),
            ["tip"] = TypeCode(invoice.Type),
            ["tarih"] = invoice.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["no"] = invoice.Number,
            ["ettn"] = invoice.Uuid.ToString(),
            ["parabirimi"] = invoice.Currency,
            ["malhizmettoplam"] = N(totals.LineExtension)
        };
        foreach (var vat in totals.Vat)
        {
            string rate = vat.Rate.ToString("0.##", CultureInfo.InvariantCulture);
            data[$"kdvmatrah({rate})"] = N(vat.Taxable);
            data[$"hesaplanankdv({rate})"] = N(vat.Vat);
        }
        data["vergidahil"] = N(totals.TaxInclusive);
        data["odenecek"] = N(totals.Payable);
        return JsonSerializer.Serialize(data, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    internal static string ProfileId(InvoiceProfile profile) => profile switch
    {
        InvoiceProfile.Commercial => "TICARIFATURA",
        InvoiceProfile.Archive => "EARSIVFATURA",
        _ => "TEMELFATURA"
    };

    internal static string TypeCode(InvoiceType type) => type switch
    {
        InvoiceType.Return => "IADE",
        InvoiceType.Withholding => "TEVKIFAT",
        InvoiceType.Exemption => "ISTISNA",
        InvoiceType.SpecialBase => "OZELMATRAH",
        InvoiceType.RegisteredExport => "IHRACKAYITLI",
        _ => "SATIS"
    };

    private static string Money(decimal value, string currency)
        => value.ToString("#,0.00", Tr) + " " + (currency == "TRY" ? "TL" : currency);

    private static string Percent(decimal value) => "%" + value.ToString("0.##", Tr);

    private static string UnitName(string code) => code switch
    {
        "C62" or "NIU" => "Adet",
        "KGM" => "Kg",
        "GRM" => "Gr",
        "LTR" => "Lt",
        "MTR" => "M",
        "MTK" => "M²",
        "MTQ" => "M³",
        "HUR" => "Saat",
        "DAY" => "Gün",
        "MON" => "Ay",
        "ANN" => "Yıl",
        "SET" => "Set",
        "BX" => "Kutu",
        "PA" => "Paket",
        _ => code
    };
}
