<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.DataExchange

## Registration

- `IServiceCollection AddIronNetDataExchange(this IServiceCollection services, IConfiguration? configuration = null)`: Registers `IDataExporter` and `IDataImporter`. Settings come from "IronNet:Services:DataExchange" (delimiter, limits, formula escaping); without a configuration the defaults apply.

## `IDataExporter`

Writes rows to CSV or Excel. Columns come from the row type's public properties (see `ExchangeColumnAttribute`); export a DTO rather than an entity so no internal field leaks into a file.

- `Task ExportAsync<T>(IEnumerable<T> rows, DataFormat format, Stream output, CancellationToken cancellationToken = default)`: Writes the rows to `output`. Excel files are built in memory first, then copied asynchronously.
- `Task ExportAsync<T>(IAsyncEnumerable<T> rows, DataFormat format, Stream output, CancellationToken cancellationToken = default)`: Streams rows from the database (e.g. EF Core's AsAsyncEnumerable) without loading them all first.
- `Task<ExportFile> ExportFileAsync<T>(IEnumerable<T> rows, DataFormat format, string fileName, CancellationToken cancellationToken = default)`: Builds a downloadable file. The extension is added to `fileName` when missing. With no rows this is an empty template (headers only) to fill in for an import.

## `IDataImporter`

Reads CSV or Excel files into typed rows. Cell errors are collected per row instead of thrown, so the user gets every problem in one go; only a file that cannot be read at all, or is over the limits, throws `ImportException`.

- `Task<ImportResult<T>> ImportAsync<T>(Stream input, DataFormat format, CancellationToken cancellationToken = default) where T : new()`: Reads `input`. The first non-empty row is the header; columns are matched by header text (property name, header key or its translation, case-insensitive), unknown columns are ignored.
