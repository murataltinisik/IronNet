using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using IronNet.Core.Interfaces;
using IronNet.DataExchange.Internal;
using Microsoft.Extensions.Options;

namespace IronNet.DataExchange;

/// <inheritdoc cref="IDataExporter"/>
public sealed class DataExporter : IDataExporter
{
    private readonly DataExchangeOptions _options;
    private readonly ILocalizationService? _localization;

    /// <summary>The localization service is optional: without it headers are shown as written.</summary>
    public DataExporter(IOptions<DataExchangeOptions> options, IEnumerable<ILocalizationService> localization)
    {
        _options = options.Value;
        _localization = localization.FirstOrDefault();
    }

    public Task ExportAsync<T>(IEnumerable<T> rows, DataFormat format, Stream output, CancellationToken cancellationToken = default)
        => ExportAsync(ToAsync(rows), format, output, cancellationToken);

    public async Task ExportAsync<T>(IAsyncEnumerable<T> rows, DataFormat format, Stream output, CancellationToken cancellationToken = default)
    {
        Column[] columns = ColumnMap.For(typeof(T)).Where(c => c.CanRead).ToArray();
        string[] headers = columns.Select(c => c.HeaderText(_localization)).ToArray();

        if (format == DataFormat.Csv)
        {
            await WriteCsvAsync(rows, columns, headers, output, cancellationToken);
            return;
        }

        // ZipArchive writes synchronously, which ASP.NET Core forbids on the
        // response body; build the workbook in memory and copy it out.
        using var buffer = new MemoryStream();
        await Xlsx.WriteAsync(buffer, _options.SheetName, headers, ExcelRows(rows, columns, cancellationToken), cancellationToken);
        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken);
    }

    public async Task<ExportFile> ExportFileAsync<T>(IEnumerable<T> rows, DataFormat format, string fileName, CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await ExportAsync(rows, format, buffer, cancellationToken);

        string extension = DataFormats.Extension(format);
        if (!fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) fileName += extension;
        return new ExportFile(buffer.ToArray(), DataFormats.ContentType(format), fileName);
    }

    private async Task WriteCsvAsync<T>(IAsyncEnumerable<T> rows, Column[] columns, string[] headers, Stream output, CancellationToken cancellationToken)
    {
        char delimiter = _options.Delimiter;
        await using var writer = new StreamWriter(output, new UTF8Encoding(_options.WriteBom), bufferSize: 16 * 1024, leaveOpen: true);
        var line = new StringBuilder();

        for (int i = 0; i < headers.Length; i++)
        {
            if (i > 0) line.Append(delimiter);
            Csv.WriteField(line, headers[i], delimiter);
        }
        await writer.WriteAsync(line.Append("\r\n"), cancellationToken);

        await foreach (T row in rows.WithCancellation(cancellationToken))
        {
            line.Clear();
            for (int i = 0; i < columns.Length; i++)
            {
                if (i > 0) line.Append(delimiter);
                object? value = row is null ? null : columns[i].Property.GetValue(row);
                string text = ValueConverter.ToText(value, columns[i]);
                // Only text can be a formula; numbers and dates are written as produced.
                if (_options.EscapeFormulas && value is string or char) text = Csv.EscapeFormula(text);
                Csv.WriteField(line, text, delimiter);
            }
            await writer.WriteAsync(line.Append("\r\n"), cancellationToken);
        }

        await writer.FlushAsync(cancellationToken);
    }

    private static async IAsyncEnumerable<OutCell[]> ExcelRows<T>(IAsyncEnumerable<T> rows, Column[] columns, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (T row in rows.WithCancellation(cancellationToken))
        {
            var cells = new OutCell[columns.Length];
            for (int i = 0; i < columns.Length; i++)
            {
                object? value = row is null ? null : columns[i].Property.GetValue(row);
                cells[i] = ToCell(value, columns[i]);
            }
            yield return cells;
        }
    }

    private static OutCell ToCell(object? value, Column column)
    {
        if (value is null) return new OutCell(CellKind.Text, string.Empty);

        CellKind kind = ValueConverter.KindOf(column, value);
        return kind switch
        {
            CellKind.Boolean => new OutCell(kind, (bool)value ? "1" : "0"),
            CellKind.Date or CellKind.DateTime => new OutCell(kind, ValueConverter.ToOaDate(value).ToString("R", CultureInfo.InvariantCulture)),
            // A number with a custom Format is still a number in Excel; formatting is the reader's choice there.
            CellKind.Number => new OutCell(kind, value is double or float
                ? ((IFormattable)value).ToString("R", CultureInfo.InvariantCulture)
                : Convert.ToString(value, CultureInfo.InvariantCulture)!),
            _ => new OutCell(CellKind.Text, ValueConverter.ToText(value, column))
        };
    }

    private static async IAsyncEnumerable<T> ToAsync<T>(IEnumerable<T> rows)
    {
        foreach (T row in rows) yield return row;
        await Task.CompletedTask;
    }
}
