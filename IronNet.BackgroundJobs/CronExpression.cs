namespace IronNet.BackgroundJobs;

/// <summary>
/// A standard five-field cron expression: minute hour day-of-month month
/// day-of-week. Each field accepts <c>*</c>, numbers, lists (<c>1,15</c>),
/// ranges (<c>1-5</c>) and steps (<c>*/10</c>, <c>0-30/5</c>). Day of week is
/// 0-6 from Sunday (7 is also Sunday). As in classic cron, when both day
/// fields are restricted a day matches if either matches.
/// <example><c>"0 3 * * *"</c> every day at 03:00; <c>"*/15 * * * 1-5"</c> every 15 minutes on weekdays.</example>
/// </summary>
public sealed class CronExpression
{
    private readonly bool[] _minutes = new bool[60];
    private readonly bool[] _hours = new bool[24];
    private readonly bool[] _days = new bool[32];
    private readonly bool[] _months = new bool[13];
    private readonly bool[] _weekDays = new bool[7];
    private readonly bool _dayRestricted;
    private readonly bool _weekDayRestricted;

    public string Expression { get; }

    private CronExpression(string expression)
    {
        Expression = expression;
        string[] fields = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
            throw new FormatException($"Cron expression '{expression}' must have five fields: minute hour day month weekday.");

        Fill(_minutes, fields[0], 0, 59);
        Fill(_hours, fields[1], 0, 23);
        _dayRestricted = Fill(_days, fields[2], 1, 31);
        Fill(_months, fields[3], 1, 12);

        var weekDays = new bool[8];
        _weekDayRestricted = Fill(weekDays, fields[4], 0, 7);
        for (int i = 0; i < 7; i++) _weekDays[i] = weekDays[i];
        if (weekDays[7]) _weekDays[0] = true;
    }

    public static CronExpression Parse(string expression) => new(expression.Trim());

    /// <summary>
    /// The first occurrence strictly after <paramref name="after"/> (UTC), in
    /// <paramref name="timeZone"/> (UTC when null), or null when none exists
    /// within five years (e.g. "0 0 30 2 *").
    /// </summary>
    public DateTime? GetNextOccurrence(DateTime after, TimeZoneInfo? timeZone = null)
    {
        timeZone ??= TimeZoneInfo.Utc;
        DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(after, DateTimeKind.Utc), timeZone);
        DateTime t = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0).AddMinutes(1);
        DateTime limit = t.AddYears(5);

        while (t < limit)
        {
            if (!_months[t.Month]) { t = new DateTime(t.Year, t.Month, 1).AddMonths(1); continue; }
            if (!DayMatches(t)) { t = t.Date.AddDays(1); continue; }
            if (!_hours[t.Hour]) { t = t.Date.AddHours(t.Hour + 1); continue; }
            if (!_minutes[t.Minute]) { t = t.AddMinutes(1); continue; }

            // A local time skipped by a DST change does not exist; move on.
            if (timeZone.IsInvalidTime(t)) { t = t.AddMinutes(1); continue; }

            return TimeZoneInfo.ConvertTimeToUtc(t, timeZone);
        }

        return null;
    }

    private bool DayMatches(DateTime t)
    {
        bool day = _days[t.Day];
        bool weekDay = _weekDays[(int)t.DayOfWeek];

        if (_dayRestricted && _weekDayRestricted) return day || weekDay;
        return day && weekDay;
    }

    /// <summary>Marks the allowed values; returns false when the field is "*" (unrestricted).</summary>
    private static bool Fill(bool[] target, string field, int min, int max)
    {
        if (field == "*" || field == "?")
        {
            for (int i = min; i <= max; i++) target[i] = true;
            return false;
        }

        foreach (string part in field.Split(','))
        {
            string range = part;
            int step = 1;

            int slash = part.IndexOf('/');
            if (slash >= 0)
            {
                range = part[..slash];
                step = ParseNumber(part[(slash + 1)..], 1, max, field);
            }

            int from, to;
            if (range == "*") { from = min; to = max; }
            else if (range.Contains('-'))
            {
                string[] bounds = range.Split('-');
                from = ParseNumber(bounds[0], min, max, field);
                to = ParseNumber(bounds[1], min, max, field);
                if (from > to) throw new FormatException($"Cron range '{range}' is reversed.");
            }
            else
            {
                from = ParseNumber(range, min, max, field);
                to = slash >= 0 ? max : from;
            }

            for (int i = from; i <= to; i += step) target[i] = true;
        }

        return true;
    }

    private static int ParseNumber(string text, int min, int max, string field)
    {
        if (!int.TryParse(text, out int value) || value < min || value > max)
            throw new FormatException($"Cron field '{field}' has an invalid value '{text}' (allowed {min}-{max}).");
        return value;
    }

    public override string ToString() => Expression;
}
