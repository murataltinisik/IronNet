namespace IronNet.EInvoice;

/// <summary>GİB scenario (ProfileID).</summary>
public enum InvoiceProfile
{
    /// <summary>TEMELFATURA: e-Fatura between registered users, no acceptance step.</summary>
    Basic,
    /// <summary>TICARIFATURA: e-Fatura the buyer accepts or rejects within 8 days.</summary>
    Commercial,
    /// <summary>EARSIVFATURA: the buyer is not an e-Fatura user (people, unregistered companies).</summary>
    Archive
}

/// <summary>Invoice type (InvoiceTypeCode).</summary>
public enum InvoiceType
{
    /// <summary>SATIS</summary>
    Sale,
    /// <summary>IADE: a return; needs <see cref="Invoice.ReturnOf"/>.</summary>
    Return,
    /// <summary>TEVKIFAT: lines with VAT withholding.</summary>
    Withholding,
    /// <summary>ISTISNA: VAT-exempt lines (0 % with an exemption code).</summary>
    Exemption,
    /// <summary>OZELMATRAH</summary>
    SpecialBase,
    /// <summary>IHRACKAYITLI</summary>
    RegisteredExport
}

/// <summary>A seller or a buyer.</summary>
public sealed class InvoiceParty
{
    /// <summary>VKN (10 digits, companies) or TCKN (11 digits, people).</summary>
    public required string TaxNumber { get; init; }
    /// <summary>Company title; for a person (TCKN) use <see cref="FirstName"/> and <see cref="LastName"/>.</summary>
    public string? Name { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    /// <summary>Vergi dairesi.</summary>
    public string? TaxOffice { get; init; }
    public string? Street { get; init; }
    public string? BuildingNumber { get; init; }
    /// <summary>İlçe.</summary>
    public required string District { get; init; }
    /// <summary>İl.</summary>
    public required string City { get; init; }
    public string? PostalCode { get; init; }
    public string Country { get; init; } = "Türkiye";
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Website { get; init; }
    /// <summary>Ticaret sicil no / MERSİS no, written as extra identifications when given.</summary>
    public string? MersisNumber { get; init; }
    public string? TradeRegistryNumber { get; init; }

    public bool IsPerson => TaxNumber.Length == 11;
    public string Scheme => IsPerson ? "TCKN" : "VKN";
    public string DisplayName => Name ?? $"{FirstName} {LastName}".Trim();
}

/// <summary>VAT withholding (KDV tevkifatı) on a line: <c>new Withholding("616", 50)</c> for 5/10.</summary>
public sealed record Withholding(string Code, decimal Percent, string? Name = null);

public sealed class InvoiceLine
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? SellerItemCode { get; init; }
    public required decimal Quantity { get; init; }
    /// <summary>UN/ECE unit code: C62 (adet), KGM (kg), LTR, MTR, MTK (m²), HUR (saat), DAY, MON, SET, BX…</summary>
    public string UnitCode { get; init; } = "C62";
    /// <summary>Unit price before discount and VAT.</summary>
    public required decimal UnitPrice { get; init; }
    /// <summary>Discount as a percentage of quantity × price…</summary>
    public decimal DiscountPercent { get; init; }
    /// <summary>…or as an amount (used when <see cref="DiscountPercent"/> is 0).</summary>
    public decimal DiscountAmount { get; init; }
    /// <summary>KDV rate: 0, 1, 10 or 20.</summary>
    public required decimal VatRate { get; init; }
    /// <summary>GİB exemption code for 0 % VAT (e.g. 351 "KDV - İstisna Olmayan Diğer", 301 export).</summary>
    public string? ExemptionCode { get; init; }
    public string? ExemptionReason { get; init; }
    public Withholding? Withholding { get; init; }
    public string? Note { get; init; }
}

public sealed class Invoice
{
    /// <summary>16 characters: 3-character series, 4-digit year, 9-digit sequence ("ABC2026000000001"); see <see cref="InvoiceNumbers"/>.</summary>
    public required string Number { get; init; }
    /// <summary>ETTN: the document's UUID; keep it with the invoice, it identifies it at GİB.</summary>
    public Guid Uuid { get; init; } = Guid.NewGuid();
    public required DateOnly IssueDate { get; init; }
    public TimeOnly IssueTime { get; init; } = new(12, 0);
    public InvoiceProfile Profile { get; init; } = InvoiceProfile.Basic;
    public InvoiceType Type { get; init; } = InvoiceType.Sale;
    /// <summary>ISO code; with anything but TRY give <see cref="ExchangeRate"/> (TCMB rate of the previous day).</summary>
    public string Currency { get; init; } = "TRY";
    public decimal? ExchangeRate { get; init; }
    public required InvoiceParty Seller { get; init; }
    public required InvoiceParty Buyer { get; init; }
    public required IReadOnlyList<InvoiceLine> Lines { get; init; }
    /// <summary>Free notes printed on the invoice (e.g. TurkishNumberWords.InvoiceLine(total) from IronNet.Turkiye).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    public string? OrderNumber { get; init; }
    public DateOnly? OrderDate { get; init; }
    /// <summary>For returns: the invoice being returned.</summary>
    public (string Number, DateOnly Date)? ReturnOf { get; init; }
    /// <summary>e-Arşiv only: true when the invoice is sent electronically (ELEKTRONIK), false for paper (KAGIT).</summary>
    public bool SentElectronically { get; init; } = true;
    /// <summary>e-Arşiv internet sales: the order's web site, payment date and means can be given in notes.</summary>
    public string? PaymentNote { get; init; }
}
