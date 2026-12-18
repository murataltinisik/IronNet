using System.Globalization;

namespace IronNet.Turkiye;

/// <summary>
/// Numbers and amounts in Turkish words, as invoices and cheques write them
/// ("Yalnız bin iki yüz otuz dört Türk lirası elli kuruş").
/// </summary>
public static class TurkishNumberWords
{
    private static readonly string[] Ones = ["", "bir", "iki", "üç", "dört", "beş", "altı", "yedi", "sekiz", "dokuz"];
    private static readonly string[] Tens = ["", "on", "yirmi", "otuz", "kırk", "elli", "altmış", "yetmiş", "seksen", "doksan"];
    private static readonly string[] Scales = ["", "bin", "milyon", "milyar", "trilyon", "katrilyon", "kentilyon"];

    /// <summary>Main and minor unit names by ISO currency code.</summary>
    public static IDictionary<string, (string Main, string Minor)> Currencies { get; } =
        new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["TRY"] = ("Türk lirası", "kuruş"),
            ["USD"] = ("ABD doları", "sent"),
            ["EUR"] = ("avro", "sent"),
            ["GBP"] = ("İngiliz sterlini", "peni"),
            ["CHF"] = ("İsviçre frangı", "santim")
        };

    /// <summary>1234 → "bin iki yüz otuz dört"; 0 → "sıfır"; negatives start with "eksi".</summary>
    public static string ToWords(long number)
    {
        if (number == 0) return "sıfır";
        if (number < 0) return "eksi " + ToWords(number == long.MinValue ? long.MaxValue : -number);

        var parts = new List<string>();
        for (int scale = 0; number > 0; scale++, number /= 1000)
        {
            int group = (int)(number % 1000);
            if (group == 0) continue;
            // "bin", not "bir bin"; every other scale keeps "bir" ("bir milyon").
            string words = scale == 1 && group == 1 ? "" : Group(group);
            parts.Insert(0, string.Join(' ', new[] { words, Scales[scale] }.Where(w => w.Length > 0)));
        }
        return string.Join(' ', parts);
    }

    /// <summary>
    /// An amount with its currency: 1234.50m → "bin iki yüz otuz dört Türk
    /// lirası elli kuruş". Rounded to two decimals; an unknown currency is
    /// written with its code.
    /// </summary>
    public static string Amount(decimal amount, string currency = "TRY")
    {
        decimal rounded = Math.Round(Math.Abs(amount), 2, MidpointRounding.AwayFromZero);
        long main = (long)decimal.Truncate(rounded);
        int minor = (int)((rounded - main) * 100);
        var (mainName, minorName) = Currencies.TryGetValue(currency, out var names) ? names : (currency.ToUpperInvariant(), "");

        var parts = new List<string>();
        if (amount < 0 && rounded != 0) parts.Add("eksi");
        if (main > 0 || minor == 0) parts.Add($"{ToWords(main)} {mainName}");
        if (minor > 0) parts.Add(minorName.Length > 0 ? $"{ToWords(minor)} {minorName}" : $"{minor:00}/100");
        return string.Join(' ', parts);
    }

    /// <summary>The invoice line: "YALNIZ BİN İKİ YÜZ OTUZ DÖRT TÜRK LİRASI ELLİ KURUŞ".</summary>
    public static string InvoiceLine(decimal amount, string currency = "TRY")
        => ("Yalnız " + Amount(amount, currency)).ToUpper(CultureInfo.GetCultureInfo("tr-TR"));

    private static string Group(int n)
    {
        var words = new List<string>(3);
        int hundreds = n / 100, tens = n / 10 % 10, ones = n % 10;
        if (hundreds > 0) words.Add(hundreds == 1 ? "yüz" : Ones[hundreds] + " yüz");
        if (tens > 0) words.Add(Tens[tens]);
        if (ones > 0) words.Add(Ones[ones]);
        return string.Join(' ', words);
    }
}
