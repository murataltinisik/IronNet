using IronNet.Core.Interfaces;
using IronNet.DataExchange.Internal;
using Microsoft.Extensions.Options;

namespace IronNet.DataExchange;

/// <inheritdoc cref="IDataImporter"/>
public sealed class DataImporter : IDataImporter
{
    /// <summary>Longest piece of a bad value quoted back in an error message.</summary>
    private const int QuotedValueLength = 50;

    private readonly DataExchangeOptions _options;
    private readonly ILocalizationService? _localization;

    /// <summary>The localization service is optional: without it messages are English and only property names and header keys match.</summary>
    public DataImporter(IOptions<DataExchangeOptions> options, IEnumerable<ILocalizationService> localization)
    {
        _options = options.Value;
        _localization = localization.FirstOrDefault();
    }

    public async Task<ImportResult<T>> ImportAsync<T>(Stream input, DataFormat format, CancellationToken cancellationToken = default) where T : new()
    {
        IReadOnlyList<RawRow> rows;
        try
        {
            rows = await ReadAsync(input, format, cancellationToken);
        }
        catch (ImportLimitException limit)
        {
            throw Refuse(limit.Limit);
        }

        var result = new ImportResult<T>();
        if (rows.Count == 0) return result;

        Column[] columns = ColumnMap.For(typeof(T)).Where(c => c.CanWrite).ToArray();
        RawRow header = rows[0];
        Column?[] byPosition = MatchHeader(header, columns);

        // A required column that is not in the file makes every row wrong;
        // one error per column says it better than one per row.
        foreach (Column missing in columns.Where(c => c.Required && !byPosition.Contains(c)))
        {
            string name = missing.HeaderText(_localization);
            result.Errors.Add(new ImportError(header.RowNumber, name,
                Translate("Exceptions.Import.MissingColumn", "The column '{0}' is missing.", name)));
        }
        if (!result.IsValid) return result;

        if (rows.Count - 1 > _options.MaxRows) throw Refuse(ImportLimit.TooManyRows);

        for (int r = 1; r < rows.Count; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RawRow row = rows[r];
            if (row.Cells.All(c => c.IsEmpty)) continue;

            var item = new T();
            bool valid = true;

            for (int i = 0; i < byPosition.Length; i++)
            {
                if (byPosition[i] is not { } column) continue;
                Cell cell = i < row.Cells.Length ? row.Cells[i] : default;
                if (cell.Text is { } raw && _options.EscapeFormulas && format == DataFormat.Csv)
                    cell = cell with { Text = Csv.UnescapeFormula(raw) };

                string name = column.HeaderText(_localization);
                if (cell.IsEmpty)
                {
                    if (column.Required)
                    {
                        valid = false;
                        result.Errors.Add(new ImportError(row.RowNumber, name,
                            Translate("Exceptions.Import.Required", "'{0}' must not be empty.", name)));
                    }
                    else if (column.AcceptsNull)
                    {
                        column.Property.SetValue(item, null);
                    }
                    continue;
                }

                if (!ValueConverter.TryParse(cell, column, out object? value))
                {
                    valid = false;
                    string quoted = cell.Text!.Length > QuotedValueLength ? cell.Text[..QuotedValueLength] + "…" : cell.Text;
                    result.Errors.Add(new ImportError(row.RowNumber, name,
                        Translate("Exceptions.Import.InvalidValue", "'{0}' is not a valid value for '{1}'.", quoted, name)));
                    continue;
                }

                column.Property.SetValue(item, value);
            }

            if (valid) result.Rows.Add(new ImportRow<T>(row.RowNumber, item));

            if (result.Errors.Count >= _options.MaxErrors)
            {
                result.Truncated = r < rows.Count - 1;
                break;
            }
        }

        return result;
    }

    private async Task<IReadOnlyList<RawRow>> ReadAsync(Stream input, DataFormat format, CancellationToken cancellationToken)
    {
        if (format == DataFormat.Csv)
        {
            string text = await Csv.ReadTextAsync(input, _options.MaxFileBytes, cancellationToken);
            char delimiter = Csv.DetectDelimiter(text, _options.Delimiter);
            var rows = new List<RawRow>();
            foreach (RawRow row in Csv.Parse(text, delimiter, _options.MaxCellLength))
            {
                rows.Add(row);
                if (rows.Count > _options.MaxRows + 1) throw new ImportLimitException(ImportLimit.TooManyRows);
            }
            return rows;
        }

        // ZipArchive needs a seekable stream; uploads usually are not. The
        // compressed size is capped by the same limit as the inflated parts.
        Stream source = input;
        MemoryStream? copy = null;
        try
        {
            if (!input.CanSeek)
            {
                copy = new MemoryStream();
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (copy.Length + read > _options.MaxFileBytes) throw new ImportLimitException(ImportLimit.FileSize);
                    copy.Write(buffer, 0, read);
                }
                copy.Position = 0;
                source = copy;
            }
            else if (input.Length - input.Position > _options.MaxFileBytes)
            {
                throw new ImportLimitException(ImportLimit.FileSize);
            }

            return Xlsx.Read(source, _options.MaxFileBytes, _options.MaxCellLength, _options.MaxRows);
        }
        finally
        {
            copy?.Dispose();
        }
    }

    /// <summary>Header cell position → column, or null for a column the type does not have.</summary>
    private Column?[] MatchHeader(RawRow header, Column[] columns)
    {
        var lookup = new Dictionary<string, Column>(StringComparer.OrdinalIgnoreCase);
        foreach (Column column in columns)
        {
            foreach (string alias in column.Aliases(_localization))
            {
                lookup.TryAdd(Normalize(alias), column);
            }
        }

        var result = new Column?[header.Cells.Length];
        var used = new HashSet<Column>();
        for (int i = 0; i < header.Cells.Length; i++)
        {
            string? text = header.Cells[i].Text;
            // A second column with the same header is ignored: the first one wins.
            if (text is not null && lookup.TryGetValue(Normalize(text), out var column) && used.Add(column))
                result[i] = column;
        }
        return result;
    }

    /// <summary>Header comparison ignores case, surrounding spaces and a BOM a CSV editor may leave in the first cell.</summary>
    private static string Normalize(string header) => header.Trim().TrimStart('\uFEFF').Trim();

    private ImportException Refuse(ImportLimit limit) => limit switch
    {
        ImportLimit.FileSize => new ImportException(Translate("Exceptions.Import.TooLarge", "The file is too large.")),
        ImportLimit.CellLength => new ImportException(Translate("Exceptions.Import.CellTooLong", "A cell in the file is too long.")),
        ImportLimit.TooManyRows => new ImportException(Translate("Exceptions.Import.TooManyRows", "The file has more than {0} rows.", _options.MaxRows)),
        _ => new ImportException(Translate("Exceptions.Import.InvalidFile", "The file could not be read."))
    };

    private string Translate(string key, string fallback, params object[] args)
    {
        string? text = _localization?.Translate(key, args);
        return string.IsNullOrEmpty(text) || text == key ? string.Format(fallback, args) : text;
    }
}
