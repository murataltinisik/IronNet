using System.Text;

namespace IronNet.DataExchange.Internal;

/// <summary>RFC 4180 writing and reading with formula injection protection.</summary>
internal static class Csv
{
    private static readonly char[] _formulaStarts = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>
    /// Text that a spreadsheet would run as a formula gets a leading apostrophe.
    /// Only text values are touched: a negative number is not a formula and stays as is.
    /// </summary>
    public static string EscapeFormula(string text)
        => text.Length > 0 && Array.IndexOf(_formulaStarts, text[0]) >= 0 ? "'" + text : text;

    /// <summary>Undoes <see cref="EscapeFormula"/> so an exported file imports back unchanged.</summary>
    public static string UnescapeFormula(string text)
        => text.Length > 1 && text[0] == '\'' && Array.IndexOf(_formulaStarts, text[1]) >= 0 ? text[1..] : text;

    public static void WriteField(StringBuilder line, string value, char delimiter)
    {
        bool quote = value.Length > 0
                     && (value.IndexOfAny([delimiter, '"', '\r', '\n']) >= 0 || char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]));
        if (!quote)
        {
            line.Append(value);
            return;
        }
        line.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
    }

    /// <summary>
    /// Reads at most <paramref name="maxChars"/> characters; the encoding comes
    /// from the BOM, UTF-8 otherwise. The limit is checked while reading, so a
    /// huge upload is refused without being held in memory.
    /// </summary>
    public static async Task<string> ReadTextAsync(Stream input, long maxChars, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var text = new StringBuilder();
        char[] buffer = new char[16 * 1024];
        int read;
        while ((read = await reader.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (text.Length + read > maxChars) throw new ImportLimitException(ImportLimit.FileSize);
            text.Append(buffer, 0, read);
        }
        return text.ToString();
    }

    /// <summary>
    /// The delimiter of a file: the configured one unless the header line holds
    /// none of it but another common separator, which is what Excel writes in
    /// locales with a decimal comma (';') or what "Save as tab-delimited" gives.
    /// </summary>
    public static char DetectDelimiter(string text, char configured)
    {
        int end = 0;
        bool quoted = false;
        var counts = new Dictionary<char, int> { [configured] = 0, [','] = 0, [';'] = 0, ['\t'] = 0 };
        for (; end < text.Length; end++)
        {
            char c = text[end];
            if (c == '"') quoted = !quoted;
            else if (!quoted && (c == '\n' || c == '\r')) break;
            else if (!quoted && counts.ContainsKey(c)) counts[c]++;
        }

        if (counts[configured] > 0) return configured;
        var best = counts.MaxBy(pair => pair.Value);
        return best.Value > 0 ? best.Key : configured;
    }

    /// <summary>Splits text into records; blank lines are skipped, quoted fields may span lines.</summary>
    public static IEnumerable<RawRow> Parse(string text, char delimiter, int maxCellLength)
    {
        var fields = new List<Cell>();
        var field = new StringBuilder();
        int row = 0;
        int i = 0;
        bool quoted = false;
        bool wasQuoted = false;

        while (i < text.Length)
        {
            char c = text[i];

            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i += 2; continue; }
                    quoted = false;
                    i++;
                    continue;
                }
                Append(c);
                i++;
                continue;
            }

            if (c == '"' && field.Length == 0 && !wasQuoted)
            {
                quoted = wasQuoted = true;
                i++;
                continue;
            }

            if (c == delimiter)
            {
                EndField();
                i++;
                continue;
            }

            if (c is '\r' or '\n')
            {
                // \r\n, \n and a lone \r all end a record.
                i += c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                if (EndRecord() is { } record) yield return record;
                continue;
            }

            Append(c);
            i++;
        }

        if (quoted) throw new ImportLimitException(ImportLimit.InvalidFile);
        if (EndRecord() is { } last) yield return last;

        void Append(char c)
        {
            if (field.Length >= maxCellLength) throw new ImportLimitException(ImportLimit.CellLength);
            field.Append(c);
        }

        void EndField()
        {
            fields.Add(new Cell(field.ToString()));
            field.Clear();
            wasQuoted = false;
        }

        RawRow? EndRecord()
        {
            EndField();
            Cell[] cells = fields.ToArray();
            fields.Clear();
            if (cells.All(cell => cell.IsEmpty) && cells.Length == 1) return null;
            row++;
            return new RawRow(row, cells);
        }
    }
}
