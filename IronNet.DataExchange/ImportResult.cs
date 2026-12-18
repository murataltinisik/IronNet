namespace IronNet.DataExchange;

/// <summary>One successfully read row and the line it came from (1 is the header).</summary>
public sealed record ImportRow<T>(int RowNumber, T Item);

/// <summary>A problem with one cell, or with a whole column when <see cref="RowNumber"/> is 1 (the header).</summary>
public sealed record ImportError(int RowNumber, string Column, string Message);

/// <summary>
/// Outcome of an import. Rows with an error are not in <see cref="Rows"/>;
/// the caller decides whether to save the valid rows or reject the file.
/// </summary>
public sealed class ImportResult<T>
{
    /// <summary>Rows that were read without an error, in file order.</summary>
    public List<ImportRow<T>> Rows { get; } = [];

    /// <summary>Cell and column errors with their row numbers, in file order.</summary>
    public List<ImportError> Errors { get; } = [];

    /// <summary>True when reading stopped early because <see cref="DataExchangeOptions.MaxErrors"/> was reached.</summary>
    public bool Truncated { get; internal set; }

    /// <summary>True when the file had no errors at all.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>The items of the valid rows.</summary>
    public IEnumerable<T> Items => Rows.Select(r => r.Item);
}

/// <summary>A file produced by the exporter, ready to return from a controller (File(file.Content, file.ContentType, file.FileName)).</summary>
public sealed record ExportFile(byte[] Content, string ContentType, string FileName);
