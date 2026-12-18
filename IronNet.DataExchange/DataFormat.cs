namespace IronNet.DataExchange;

/// <summary>The file formats the exporter and importer understand.</summary>
public enum DataFormat
{
    /// <summary>Comma (or configured delimiter) separated values, RFC 4180 quoting, UTF-8.</summary>
    Csv,

    /// <summary>Office Open XML spreadsheet (.xlsx); the first worksheet is read.</summary>
    Xlsx
}

/// <summary>File name, extension and content type helpers for <see cref="DataFormat"/>.</summary>
public static class DataFormats
{
    /// <summary>The MIME type to send with a file of the given format.</summary>
    public static string ContentType(DataFormat format) => format switch
    {
        DataFormat.Csv => "text/csv; charset=utf-8",
        _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    };

    /// <summary>The file extension of the format, with the dot (".csv", ".xlsx").</summary>
    public static string Extension(DataFormat format) => format == DataFormat.Csv ? ".csv" : ".xlsx";

    /// <summary>
    /// Picks the format from an uploaded file's name. Returns false for any
    /// other extension (including the old binary ".xls", which is not supported)
    /// so the caller can refuse the upload instead of guessing.
    /// </summary>
    public static bool TryFromFileName(string? fileName, out DataFormat format)
    {
        string extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        format = extension == ".xlsx" ? DataFormat.Xlsx : DataFormat.Csv;
        return extension is ".csv" or ".txt" or ".xlsx";
    }
}
