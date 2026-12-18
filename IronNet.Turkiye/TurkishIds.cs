namespace IronNet.Turkiye;

/// <summary>
/// Checks of Turkish identity and tax numbers. They only prove the number is
/// well formed (check digits); whether it belongs to someone needs a query to
/// NVI or GİB.
/// </summary>
public static class TurkishIds
{
    /// <summary>
    /// T.C. Kimlik No (also the foreigners' "99…" numbers): 11 digits, not
    /// starting with 0, with the two check digits of the population register.
    /// </summary>
    public static bool IsValidTckn(string? value)
    {
        if (value is null || value.Length != 11 || value[0] == '0' || !AllDigits(value)) return false;

        int odd = 0, even = 0;
        for (int i = 0; i < 9; i++)
        {
            int d = value[i] - '0';
            if (i % 2 == 0) odd += d; else even += d;
        }

        // ((odd * 7) - even) can be negative; the register uses the positive remainder.
        int tenth = ((odd * 7 - even) % 10 + 10) % 10;
        if (tenth != value[9] - '0') return false;

        int sum = odd + even + tenth;
        return sum % 10 == value[10] - '0';
    }

    /// <summary>Vergi Kimlik No of companies: 10 digits with GİB's check digit.</summary>
    public static bool IsValidVkn(string? value)
    {
        if (value is null || value.Length != 10 || !AllDigits(value)) return false;

        int sum = 0;
        for (int i = 0; i < 9; i++)
        {
            int t = (value[i] - '0' + 9 - i) % 10;
            // A 9 stays 9; anything else is weighted by a power of two modulo 9.
            sum += t == 9 ? 9 : t * (1 << (9 - i)) % 9;
        }

        int check = (10 - sum % 10) % 10;
        return check == value[9] - '0';
    }

    /// <summary>
    /// A tax number as invoices take it: a VKN (companies) or a TCKN (people
    /// and sole proprietors).
    /// </summary>
    public static bool IsValidTaxNumber(string? value) => IsValidVkn(value) || IsValidTckn(value);

    /// <summary>"VKN" or "TCKN" for a valid number (the schemeID e-invoices use), otherwise null.</summary>
    public static string? TaxNumberScheme(string? value)
        => IsValidVkn(value) ? "VKN" : IsValidTckn(value) ? "TCKN" : null;

    internal static bool AllDigits(string value)
    {
        foreach (char c in value)
            if (c is < '0' or > '9') return false;
        return true;
    }
}
