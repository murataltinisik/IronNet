using System.Globalization;
using System.Text;

namespace IronNet.Turkiye;

/// <summary>A province (il) with its plate code.</summary>
public sealed record Province(int Code, string Name);

/// <summary>The 81 provinces of Türkiye, by plate code.</summary>
public static class Provinces
{
    private static readonly string[] Names =
    [
        "Adana", "Adıyaman", "Afyonkarahisar", "Ağrı", "Amasya", "Ankara", "Antalya", "Artvin", "Aydın", "Balıkesir",
        "Bilecik", "Bingöl", "Bitlis", "Bolu", "Burdur", "Bursa", "Çanakkale", "Çankırı", "Çorum", "Denizli",
        "Diyarbakır", "Edirne", "Elazığ", "Erzincan", "Erzurum", "Eskişehir", "Gaziantep", "Giresun", "Gümüşhane", "Hakkari",
        "Hatay", "Isparta", "Mersin", "İstanbul", "İzmir", "Kars", "Kastamonu", "Kayseri", "Kırklareli", "Kırşehir",
        "Kocaeli", "Konya", "Kütahya", "Malatya", "Manisa", "Kahramanmaraş", "Mardin", "Muğla", "Muş", "Nevşehir",
        "Niğde", "Ordu", "Rize", "Sakarya", "Samsun", "Siirt", "Sinop", "Sivas", "Tekirdağ", "Tokat",
        "Trabzon", "Tunceli", "Şanlıurfa", "Uşak", "Van", "Yozgat", "Zonguldak", "Aksaray", "Bayburt", "Karaman",
        "Kırıkkale", "Batman", "Şırnak", "Bartın", "Ardahan", "Iğdır", "Yalova", "Karabük", "Kilis", "Osmaniye",
        "Düzce"
    ];

    /// <summary>All provinces in plate-code order.</summary>
    public static IReadOnlyList<Province> All { get; } = Names.Select((name, i) => new Province(i + 1, name)).ToArray();

    /// <summary>The province with plate code <paramref name="code"/> (1–81), otherwise null.</summary>
    public static Province? Find(int code) => code is >= 1 and <= 81 ? All[code - 1] : null;

    /// <summary>
    /// The province named <paramref name="name"/>, ignoring case and Turkish
    /// letters ("istanbul", "ISTANBUL", "Şanlıurfa", "sanliurfa").
    /// </summary>
    public static Province? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string key = Fold(name);
        return All.FirstOrDefault(p => Fold(p.Name) == key);
    }

    /// <summary>Lower case ASCII without Turkish letters, for comparisons.</summary>
    internal static string Fold(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value.Trim().ToLower(CultureInfo.GetCultureInfo("tr-TR")))
            sb.Append(c switch
            {
                'ç' => 'c', 'ğ' => 'g', 'ı' => 'i', 'ö' => 'o', 'ş' => 's', 'ü' => 'u', 'â' => 'a', 'î' => 'i', 'û' => 'u',
                _ => c
            });
        return sb.ToString();
    }
}

/// <summary>Turkish vehicle licence plates ("34 ABC 123").</summary>
public static class LicensePlates
{
    /// <summary>Upper case without spaces: "34 abc 123" → "34ABC123".</summary>
    public static string Normalize(string value)
        => new(value.Where(c => !char.IsWhiteSpace(c) && c != '-').Select(char.ToUpperInvariant).ToArray());

    /// <summary>
    /// A plate of a province (01–81) with 1 letter and 4–5 digits, 2 letters and
    /// 3–4 digits, or 3 letters and 2–3 digits.
    /// </summary>
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string plate = Normalize(value);
        if (plate.Length < 5 || !char.IsAsciiDigit(plate[0]) || !char.IsAsciiDigit(plate[1])) return false;

        int province = (plate[0] - '0') * 10 + plate[1] - '0';
        if (province is < 1 or > 81) return false;

        int i = 2, letters = 0;
        while (i < plate.Length && char.IsAsciiLetterUpper(plate[i])) { i++; letters++; }
        int digits = plate.Length - i;
        if (digits == 0 || !TurkishIds.AllDigits(plate[i..])) return false;

        return letters switch
        {
            1 => digits is 4 or 5,
            2 => digits is 3 or 4,
            3 => digits is 2 or 3,
            _ => false
        };
    }

    /// <summary>"34ABC123" → "34 ABC 123".</summary>
    public static string Format(string value)
    {
        string plate = Normalize(value);
        int i = 2;
        while (i < plate.Length && char.IsAsciiLetter(plate[i])) i++;
        return plate.Length < 3 ? plate : $"{plate[..2]} {plate[2..i]} {plate[i..]}".Trim();
    }
}

/// <summary>Turkish mobile numbers.</summary>
public static class TurkishPhones
{
    /// <summary>
    /// A Turkish mobile number in any common spelling ("0532 123 45 67",
    /// "+90 532 123 4567", "5321234567").
    /// </summary>
    public static bool IsValidMobile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(c => char.IsLetter(c))) return false;
        try
        {
            string e164 = IronNet.Core.Messaging.PhoneNumbers.ToE164(value);
            return e164.Length == 13 && e164.StartsWith("+905", StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
