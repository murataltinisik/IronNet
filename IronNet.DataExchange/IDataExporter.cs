namespace IronNet.DataExchange;

/// <summary>
/// Writes rows to CSV or Excel. Columns come from the row type's public
/// properties (see <see cref="ExchangeColumnAttribute"/>); export a DTO rather
/// than an entity so no internal field leaks into a file.
/// </summary>
public interface IDataExporter
{
    /// <summary>Writes the rows to <paramref name="output"/>. Excel files are built in memory first, then copied asynchronously.</summary>
    Task ExportAsync<T>(IEnumerable<T> rows, DataFormat format, Stream output, CancellationToken cancellationToken = default);

    /// <summary>Streams rows from the database (e.g. EF Core's AsAsyncEnumerable) without loading them all first.</summary>
    Task ExportAsync<T>(IAsyncEnumerable<T> rows, DataFormat format, Stream output, CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds a downloadable file. The extension is added to <paramref name="fileName"/>
    /// when missing. With no rows this is an empty template (headers only) to fill in for an import.
    /// </summary>
    Task<ExportFile> ExportFileAsync<T>(IEnumerable<T> rows, DataFormat format, string fileName, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads CSV or Excel files into typed rows. Cell errors are collected per row
/// instead of thrown, so the user gets every problem in one go; only a file
/// that cannot be read at all, or is over the limits, throws <see cref="ImportException"/>.
/// </summary>
public interface IDataImporter
{
    /// <summary>
    /// Reads <paramref name="input"/>. The first non-empty row is the header;
    /// columns are matched by header text (property name, header key or its
    /// translation, case-insensitive), unknown columns are ignored.
    /// </summary>
    Task<ImportResult<T>> ImportAsync<T>(Stream input, DataFormat format, CancellationToken cancellationToken = default) where T : new();
}
