using System.Globalization;

namespace IronNet.DataExchange.Internal;

/// <summary>How a value is stored in an Excel cell.</summary>
internal enum CellKind { Text, Number, Boolean, Date, DateTime }

/// <summary>
/// Converts between property values and cell text. Files are written with the
/// invariant culture so they read back the same on every server; on import the
/// current culture is tried as well, because people edit CSV files in their
/// own locale's Excel ("1,5" for 1.5).
/// </summary>
internal static class ValueConverter
{
    private static readonly HashSet<Type> _numbers =
    [
        typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint),
        typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)
    ];

    private static readonly string[] _trueWords = ["true", "1", "yes", "y", "evet", "e"];
    private static readonly string[] _falseWords = ["false", "0", "no", "n", "hayır", "hayir", "h"];

    /// <summary>The largest integer Excel keeps exactly (15 significant digits); bigger ones go out as text.</summary>
    private const decimal MaxExactExcelNumber = 999_999_999_999_999m;

    public static bool IsSupported(Type type)
        => type == typeof(string) || type == typeof(bool) || type == typeof(Guid) || type == typeof(char)
           || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly)
           || type == typeof(TimeOnly) || type == typeof(TimeSpan) || type.IsEnum || _numbers.Contains(type);

    /// <summary>The cell type an Excel export uses for a value of this type.</summary>
    public static CellKind KindOf(Column column, object value)
    {
        Type type = column.ValueType;
        if (type == typeof(bool)) return CellKind.Boolean;
        if (type == typeof(DateOnly)) return CellKind.Date;
        if (type == typeof(DateTime))
            return ((DateTime)value).TimeOfDay == TimeSpan.Zero ? CellKind.Date : CellKind.DateTime;
        if (type == typeof(DateTimeOffset)) return CellKind.DateTime;
        if (value is double d && !double.IsFinite(d) || value is float f && !float.IsFinite(f)) return CellKind.Text;
        if (_numbers.Contains(type))
        {
            // Excel stores doubles: long ids and similar would be rounded.
            decimal? exact = type == typeof(float) || type == typeof(double) ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            return exact is null || Math.Abs(exact.Value) <= MaxExactExcelNumber ? CellKind.Number : CellKind.Text;
        }
        return CellKind.Text;
    }

    /// <summary>OLE automation date for an Excel date cell.</summary>
    public static double ToOaDate(object value) => value switch
    {
        DateTime dateTime => dateTime.ToOADate(),
        DateOnly date => date.ToDateTime(TimeOnly.MinValue).ToOADate(),
        // The clock time the value was recorded with, as a person reading it expects.
        DateTimeOffset offset => offset.DateTime.ToOADate(),
        _ => throw new ArgumentException("Not a date.", nameof(value))
    };

    /// <summary>Invariant text of a value; the column's Format wins when set.</summary>
    public static string ToText(object? value, Column column)
    {
        if (value is null) return string.Empty;
        if (!string.IsNullOrEmpty(column.Format) && value is IFormattable custom)
            return custom.ToString(column.Format, CultureInfo.InvariantCulture);

        return value switch
        {
            string text => text,
            bool flag => flag ? "true" : "false",
            DateTime dateTime => dateTime.TimeOfDay == TimeSpan.Zero
                ? dateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset offset => offset.ToString("yyyy-MM-dd HH:mm:sszzz", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            Enum member => member.ToString(),
            // "R" keeps every digit of a double so it reads back to the same value.
            double number => number.ToString("R", CultureInfo.InvariantCulture),
            float number => number.ToString("R", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };
    }

    /// <summary>
    /// Parses a cell into the column's type. Returns false when the text is not
    /// a valid value; an empty cell gives null (the caller decides whether that
    /// is allowed).
    /// </summary>
    public static bool TryParse(Cell cell, Column column, out object? value)
    {
        value = null;
        string? text = cell.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return true;

        Type type = column.ValueType;
        string? format = column.Format;

        if (type == typeof(string))
        {
            // Strings keep their spaces: only the emptiness check trims.
            value = cell.Text;
            return true;
        }

        if (type == typeof(bool))
        {
            if (_trueWords.Contains(text, StringComparer.OrdinalIgnoreCase)) { value = true; return true; }
            if (_falseWords.Contains(text, StringComparer.OrdinalIgnoreCase)) { value = false; return true; }
            return false;
        }

        if (type.IsEnum)
        {
            // Names only: a number would let any integer in, defined or not.
            if (Enum.TryParse(type, text, ignoreCase: true, out object? member)
                && !char.IsDigit(text[0]) && text[0] != '-'
                && Enum.IsDefined(type, member!))
            {
                value = member;
                return true;
            }
            return false;
        }

        if (_numbers.Contains(type)) return TryParseNumber(text, type, out value);

        if (type == typeof(Guid))
        {
            bool ok = Guid.TryParse(text, out Guid guid);
            value = guid;
            return ok;
        }

        if (type == typeof(char))
        {
            value = text[0];
            return text.Length == 1;
        }

        if (type == typeof(DateTime) || type == typeof(DateOnly) || type == typeof(DateTimeOffset))
        {
            if (!TryParseDate(text, cell.IsNumber, format, out DateTime dateTime, out DateTimeOffset? offset)) return false;
            // Each branch boxed on its own: a plain ?: would convert DateTime to DateTimeOffset.
            value = type == typeof(DateOnly) ? DateOnly.FromDateTime(dateTime)
                : type == typeof(DateTimeOffset) ? (object)(offset ?? new DateTimeOffset(dateTime, TimeSpan.Zero))
                : dateTime;
            return true;
        }

        if (type == typeof(TimeOnly) || type == typeof(TimeSpan))
        {
            TimeSpan time;
            if (cell.IsNumber && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double fraction))
                time = TimeSpan.FromDays(fraction);
            else if (!TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out time))
                return false;

            if (type == typeof(TimeSpan)) { value = time; return true; }
            if (time < TimeSpan.Zero || time >= TimeSpan.FromDays(1)) return false;
            value = TimeOnly.FromTimeSpan(time);
            return true;
        }

        return false;
    }

    private static bool TryParseNumber(string text, Type type, out object? value)
    {
        value = null;
        // Invariant first without thousands separators, so "1,5" is not read as 15.
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)
            && !decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out number))
        {
            if (type != typeof(double) && type != typeof(float)) return false;
            // Doubles outside decimal's range ("1e300").
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double big)) return false;
            value = type == typeof(float) ? (object)(float)big : big;
            return type == typeof(double) || !float.IsInfinity((float)big);
        }

        try
        {
            // Integers must be whole: 2.5 in a quantity column is an error, not 2.
            if (type != typeof(decimal) && type != typeof(double) && type != typeof(float) && number != decimal.Truncate(number))
                return false;
            value = Convert.ChangeType(number, type, CultureInfo.InvariantCulture);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool TryParseDate(string text, bool isNumber, string? format, out DateTime value, out DateTimeOffset? offset)
    {
        offset = null;
        value = default;

        // Excel stores dates as day numbers; only trust that for numeric cells.
        if (isNumber && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double days))
        {
            if (days < -657435 || days > 2958465) return false;
            value = DateTime.FromOADate(days);
            return true;
        }

        if (!string.IsNullOrEmpty(format))
        {
            if (DateTimeOffset.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var exact))
            {
                value = exact.DateTime;
                offset = HasOffset(format) ? exact : null;
                return true;
            }
            return false;
        }

        // "04.03.2026" means 4 March in Turkey and April 3 to the invariant culture:
        // a date that is not ISO (year first) is read the way its author's locale writes it.
        bool isoLike = text.Length >= 5 && char.IsDigit(text[0]) && char.IsDigit(text[3]) && text[4] == '-';
        CultureInfo[] cultures = isoLike
            ? [CultureInfo.InvariantCulture, CultureInfo.CurrentCulture]
            : [CultureInfo.CurrentCulture, CultureInfo.InvariantCulture];
        foreach (var culture in cultures)
        {
            if (DateTimeOffset.TryParse(text, culture, DateTimeStyles.AssumeUniversal, out var parsed))
            {
                value = parsed.DateTime;
                offset = LooksLikeOffset(text) ? parsed : null;
                return true;
            }
        }
        return false;
    }

    private static bool HasOffset(string format) => format.Contains('z') || format.Contains('K');

    private static bool LooksLikeOffset(string text)
        => text.EndsWith('Z') || (text.Length > 6 && (text[^6] is '+' or '-') && text[^3] == ':');
}
