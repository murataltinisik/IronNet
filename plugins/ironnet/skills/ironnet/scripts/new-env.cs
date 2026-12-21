// Creates (or completes) the .env of an IronNet Web API from its .env.example.
//
//   dotnet run new-env.cs -- <API folder> [--database <name>] [--sql <connection>] [--redis <connection>]
//                                          [--admin-email <address>] [--admin-password <password>]
//
// Values already in .env are kept, so running it again only fills what is still empty. Generated:
// the encryption key and the JWT secret (32 random bytes, base64) and, when none is given, the first
// administrator's password. Keys issued by someone else (reCAPTCHA, SMTP) stay empty: a random
// value there would only fail later. The administrator's password is printed once, because the
// user needs it to sign in.

using System.Security.Cryptography;
using System.Text.RegularExpressions;

string? folder = args.FirstOrDefault(a => !a.StartsWith("--"));
string? Option(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

if (folder is null || !Directory.Exists(folder))
{
    Console.Error.WriteLine("Usage: dotnet run new-env.cs -- <API folder> [--database <name>] [--sql <connection>] [--redis <connection>] [--admin-email <address>] [--admin-password <password>]");
    return 2;
}

string example = new[] { ".env.example", "env.example.txt" }.Select(f => Path.Combine(folder, f)).FirstOrDefault(File.Exists) ?? "";
string target = Path.Combine(folder, ".env");
if (example == "" && !File.Exists(target))
{
    Console.Error.WriteLine($"No .env.example or env.example.txt in {Path.GetFullPath(folder)}: is this the API project folder?");
    return 2;
}

// The example keeps its comments and order; values already in .env win over it.
var lines = File.ReadAllLines(File.Exists(target) ? target : example).ToList();
if (File.Exists(target) && example != "")
{
    var present = lines.Select(Key).Where(k => k is not null).ToHashSet();
    var missing = File.ReadAllLines(example).Where(l => Key(l) is { } k && !present.Contains(k)).ToList();
    if (missing.Count > 0) lines.AddRange(["", "# Added from the example", .. missing]);
}

static string? Key(string line)
{
    var m = Regex.Match(line, @"^\s*([A-Za-z0-9_]+)\s*=");
    return m.Success ? m.Groups[1].Value : null;
}

static string Secret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

static string Password()
{
    // No characters that need quoting in a shell, a connection string or the .env reader.
    const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@%*-_+";
    while (true)
    {
        string p = new(Enumerable.Range(0, 20).Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
        if (p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit) && p.Any(c => !char.IsLetterOrDigit(c))) return p;
    }
}

var filled = new List<string>();
string? adminPassword = null;
string? database = Option("--database");

for (int i = 0; i < lines.Count; i++)
{
    string? key = Key(lines[i]);
    if (key is null) continue;
    string value = lines[i][(lines[i].IndexOf('=') + 1)..].Trim();
    string? next = null;

    if (key.EndsWith("__Encryption__Key") || key.EndsWith("__Jwt__Secret"))
        next = value == "" ? Secret() : null;
    else if (key == "Seed__Admin__Password")
        next = value == "" ? (adminPassword = Option("--admin-password") ?? Password()) : null;
    else if (key == "Seed__Admin__Email")
        next = Option("--admin-email");
    else if (key == "ConnectionStrings__SqlServer")
        next = Option("--sql") ?? (database is null ? null : Regex.Replace(value, @"(?i)(Database|Initial Catalog)=[^;]*", $"$1={database}"));
    else if (key == "ConnectionStrings__RedisServer")
        next = Option("--redis");

    if (next is null || next == value) continue;
    lines[i] = $"{key}={next}";
    filled.Add(key);
}

File.WriteAllLines(target, lines);
if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);

Console.WriteLine($"{Path.GetFullPath(target)}: {(filled.Count == 0 ? "nothing to fill" : "set " + string.Join(", ", filled))}");
if (adminPassword is not null) Console.WriteLine($"First administrator password: {adminPassword}");

var empty = lines.Select(l => (Key: Key(l), Value: l.Contains('=') ? l[(l.IndexOf('=') + 1)..].Trim() : ""))
    .Where(p => p.Key is not null && p.Value == "").Select(p => p.Key!).ToList();
if (empty.Count > 0) Console.WriteLine($"Still empty (fill in if used): {string.Join(", ", empty)}");
var sql = lines.Select(l => Key(l) == "ConnectionStrings__SqlServer" ? l : null).FirstOrDefault(l => l is not null);
if (sql is not null && Regex.IsMatch(sql, @"(?i)Password=;")) Console.WriteLine("ConnectionStrings__SqlServer has no password yet.");
return 0;
