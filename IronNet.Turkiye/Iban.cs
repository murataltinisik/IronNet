using System.Text;

namespace IronNet.Turkiye;

/// <summary>IBAN checks (ISO 13616, mod 97), with the Turkish layout checked in full.</summary>
public static class Iban
{
    /// <summary>
    /// Banks by their 5-digit EFT code (the digits after the check digits of a
    /// Turkish IBAN). Only well-known banks; an unknown code is not an error.
    /// </summary>
    public static IReadOnlyDictionary<string, string> TurkishBanks { get; } = new Dictionary<string, string>
    {
        ["00010"] = "Ziraat Bankası",
        ["00012"] = "Halkbank",
        ["00015"] = "VakıfBank",
        ["00032"] = "TEB",
        ["00046"] = "Akbank",
        ["00059"] = "Şekerbank",
        ["00062"] = "Garanti BBVA",
        ["00064"] = "İş Bankası",
        ["00067"] = "Yapı Kredi",
        ["00099"] = "ING",
        ["00111"] = "QNB",
        ["00123"] = "HSBC",
        ["00134"] = "DenizBank",
        ["00203"] = "Albaraka Türk",
        ["00205"] = "Kuveyt Türk",
        ["00206"] = "Türkiye Finans"
    };

    /// <summary>Upper case without spaces: "tr33 0006 …" → "TR330006…".</summary>
    public static string Normalize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
            if (!char.IsWhiteSpace(c) && c != '-') sb.Append(char.ToUpperInvariant(c));
        return sb.ToString();
    }

    /// <summary>
    /// A valid IBAN of any country (length 15–34, mod 97 = 1). Turkish IBANs
    /// must also have 26 characters, digits only and the reserved digit 0.
    /// Spaces are allowed; use <see cref="Normalize"/> before storing.
    /// </summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string iban = Normalize(value);
        if (iban.Length is < 15 or > 34) return false;
        if (!char.IsAsciiLetterUpper(iban[0]) || !char.IsAsciiLetterUpper(iban[1])) return false;
        if (!char.IsAsciiDigit(iban[2]) || !char.IsAsciiDigit(iban[3])) return false;

        foreach (char c in iban)
            if (!char.IsAsciiDigit(c) && !char.IsAsciiLetterUpper(c)) return false;

        if (iban.StartsWith("TR", StringComparison.Ordinal)
            && (iban.Length != 26 || !TurkishIds.AllDigits(iban[2..]) || iban[9] != '0'))
            return false;

        return Mod97(iban) == 1;
    }

    /// <summary>A valid Turkish IBAN.</summary>
    public static bool IsValidTurkish(string? value)
        => value is not null && Normalize(value).StartsWith("TR", StringComparison.Ordinal) && IsValid(value);

    /// <summary>Groups of four for display: "TR33 0006 1005 1978 6457 8413 26".</summary>
    public static string Format(string value)
    {
        string iban = Normalize(value);
        var sb = new StringBuilder(iban.Length + iban.Length / 4);
        for (int i = 0; i < iban.Length; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append(' ');
            sb.Append(iban[i]);
        }
        return sb.ToString();
    }

    /// <summary>The 5-digit EFT bank code of a valid Turkish IBAN, otherwise null.</summary>
    public static string? TurkishBankCode(string? value)
        => IsValidTurkish(value) ? Normalize(value!)[4..9] : null;

    /// <summary>The bank's name when the code is in <see cref="TurkishBanks"/>.</summary>
    public static string? TurkishBankName(string? value)
        => TurkishBankCode(value) is { } code && TurkishBanks.TryGetValue(code, out var name) ? name : null;

    private static int Mod97(string iban)
    {
        // Country and check digits move to the end; letters become 10..35. The
        // remainder is computed piecewise so no big integer is needed.
        string rearranged = iban[4..] + iban[..4];
        int remainder = 0;
        foreach (char c in rearranged)
        {
            int v = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10;
            remainder = v >= 10 ? (remainder * 100 + v) % 97 : (remainder * 10 + v) % 97;
        }
        return remainder;
    }
}
