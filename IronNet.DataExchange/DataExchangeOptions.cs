using IronNet.Core.Options;
namespace IronNet.DataExchange;

/// <summary>Settings for import and export, bound from "IronNet:Services:DataExchange".</summary>
public sealed class DataExchangeOptions : IValidatedOptions
{
    /// <summary>CSV field separator. ';' suits locales whose Excel uses a comma as the decimal separator.</summary>
    public char Delimiter { get; set; } = ',';

    /// <summary>Write a UTF-8 byte order mark so Excel opens CSV files with non-ASCII text correctly.</summary>
    public bool WriteBom { get; set; } = true;

    /// <summary>
    /// CSV injection protection: text cells starting with =, +, -, @, tab or
    /// carriage return are prefixed with an apostrophe on export, so a
    /// spreadsheet shows them as text instead of running them as formulas.
    /// The importer removes that apostrophe again. Excel exports never
    /// contain formulas, because text is written as text cells.
    /// </summary>
    public bool EscapeFormulas { get; set; } = true;

    /// <summary>Imports with more data rows are refused (ImportException) before any row is returned.</summary>
    public int MaxRows { get; set; } = 100_000;

    /// <summary>Import stops collecting rows after this many cell errors, so a wrong file does not produce a huge error list.</summary>
    public int MaxErrors { get; set; } = 100;

    /// <summary>
    /// Upper limit on the bytes read from an import: the CSV text, or the
    /// uncompressed size of the parts read from an xlsx (zip bomb protection).
    /// </summary>
    public long MaxFileBytes { get; set; } = 50 * 1024 * 1024;

    /// <summary>Longest accepted cell value in characters; longer values abort the import.</summary>
    public int MaxCellLength { get; set; } = 32_767;

    /// <summary>Name of the worksheet in exported Excel files.</summary>
    public string SheetName { get; set; } = "Data";

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(MaxRows, 1, "MaxRows")
        .AtLeast(MaxErrors, 1, "MaxErrors")
        .AtLeast(MaxFileBytes, 1024, "MaxFileBytes")
        .AtLeast(MaxCellLength, 1, "MaxCellLength")
        .When(Delimiter is '"' or '\r' or '\n', "Delimiter: cannot be a quote or a line break.");
}
