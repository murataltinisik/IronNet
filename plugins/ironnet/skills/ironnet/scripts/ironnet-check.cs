// Checks an IronNet Web API solution for mistakes that compile but fail at run time.
//
//   dotnet run ironnet-check.cs -- <solution folder>
//
// Exit code 1 when an error is found; warnings alone exit 0. The checks read the source as text
// (no build), so they run on a half-written feature too, and they follow the template's layout:
// Features/<Plural>/..., Seed/AuthorizationSeed.cs, lang/*.json.

using System.Text.Json;
using System.Text.RegularExpressions;

string root = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--")) ?? ".");
if (!Directory.Exists(root))
{
    Console.Error.WriteLine($"Not a folder: {root}");
    return 2;
}

var findings = new List<(string Level, string Check, string Where, string Message)>();
void Error(string check, string where, string message) => findings.Add(("error", check, where, message));
void Warn(string check, string where, string message) => findings.Add(("warning", check, where, message));
string Rel(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

string[] skipped = ["bin", "obj", "node_modules", ".git", "Migrations"];
var sources = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
    .Where(f => !Rel(f).Split('/').Any(part => skipped.Contains(part)))
    .ToDictionary(f => f, File.ReadAllText);

// Comments are removed so an example in a doc comment does not count as code.
string Code(string text) => Regex.Replace(text, @"//[^\n]*|/\*.*?\*/", "", RegexOptions.Singleline);
var code = sources.ToDictionary(p => p.Key, p => Code(p.Value));

static IEnumerable<string> Literals(string args) => Regex.Matches(args, "\"([^\"]*)\"").Select(m => m.Groups[1].Value);

// ---------- permissions: every [RequirePermission] needs a seed row ----------
var seedFiles = sources.Keys.Where(f => Path.GetFileName(f) == "AuthorizationSeed.cs").ToList();
string seed = string.Join("\n", seedFiles.Select(f => sources[f]));
foreach (var (file, text) in code)
    foreach (Match m in Regex.Matches(text, @"\[RequirePermission\(([^)]*)\)\]"))
        foreach (string permission in Literals(m.Groups[1].Value))
            if (seedFiles.Count == 0)
            {
                Warn("permissions", Rel(file), $"No AuthorizationSeed.cs found to check \"{permission}\" against.");
                goto doneSeed;
            }
            else if (!seed.Contains($"\"{permission}\""))
                Error("permissions", Rel(file), $"Permission \"{permission}\" has no row in AuthorizationSeed.cs: everyone, administrators too, gets 403.");
doneSeed:

// ---------- language keys: every Translate("key") in every lang/*.json ----------
var langFiles = Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories)
    .Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "lang" && !Rel(f).Split('/').Any(part => skipped.Contains(part)))
    .ToList();
var langKeys = new Dictionary<string, HashSet<string>>();
foreach (string file in langFiles)
{
    var keys = new HashSet<string>(StringComparer.Ordinal);
    void Walk(JsonElement e, string prefix)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject()) Walk(p.Value, prefix == "" ? p.Name : $"{prefix}.{p.Name}");
        else keys.Add(prefix);
    }
    try
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        Walk(doc.RootElement, "");
        langKeys[file] = keys;
    }
    catch (JsonException ex)
    {
        Error("language", Rel(file), $"Not valid JSON: {ex.Message}");
    }
}
if (langKeys.Count > 0)
{
    var used = new Dictionary<string, string>();
    foreach (var (file, text) in code)
        foreach (Match m in Regex.Matches(text, @"\.Translate\(\s*""([A-Za-z0-9_.]+)""\s*[,)]"))
            used.TryAdd(m.Groups[1].Value, file);
    foreach (var (key, file) in used.OrderBy(k => k.Key, StringComparer.Ordinal))
    {
        var missing = langKeys.Where(l => !l.Value.Contains(key)).Select(l => Path.GetFileName(l.Key)).ToList();
        if (missing.Count > 0)
            Error("language", Rel(file), $"Key \"{key}\" is missing from {string.Join(", ", missing)}: users see the key instead of a message.");
    }
}

// ---------- cache keys ----------
string Feature(string file) => Regex.Match(Rel(file), @"Features/([^/]+)/").Groups[1].Value;
var cacheRemoves = new List<(string Feature, string Key, bool Prefix)>();
foreach (var (file, text) in code)
    foreach (Match m in Regex.Matches(text, @"\[CacheRemove\(\s*""([^""]+)""\s*(?:,\s*(true|false|isPrefix:\s*(?:true|false)))?"))
        cacheRemoves.Add((Feature(file), m.Groups[1].Value, m.Groups[2].Value.Contains("true")));
foreach (var (file, text) in code)
{
    foreach (Match m in Regex.Matches(text, @"\[(Cacheable|CacheRemove)\(\s*""([^""]+)"""))
        if (m.Groups[2].Value.StartsWith("ironnet:", StringComparison.OrdinalIgnoreCase))
            Error("cache", Rel(file), $"Cache key \"{m.Groups[2].Value}\" uses the ironnet: prefix, where the framework keeps user status and sessions.");

    foreach (Match m in Regex.Matches(text, @"\[Cacheable\(\s*""([^""]+)""[^\]]*\]"))
    {
        string key = m.Groups[1].Value, feature = Feature(file);
        if (feature == "") continue;
        bool cleared = cacheRemoves.Any(r => r.Prefix ? key.StartsWith(r.Key, StringComparison.Ordinal) : key == r.Key);
        if (!cleared)
            Warn("cache", Rel(file), $"No [CacheRemove] clears \"{key}\": after a create, update or delete the list stays stale until it expires.");

        // A per-user list: the handler reads the caller, so the page must be cached per caller.
        if (!m.Value.Contains("PerUser = true"))
        {
            string handler = sources.Keys.FirstOrDefault(f => Path.GetDirectoryName(f) == Path.GetDirectoryName(file) && f.EndsWith("Handler.cs")) ?? "";
            if (handler != "" && code[handler].Contains("ICurrentUserService"))
                Error("cache", Rel(file), $"\"{key}\" is cached for everyone but its handler reads the current user: add PerUser = true, or one user's page is served to the next.");
        }
    }
}
foreach (var (feature, key, _) in cacheRemoves.Distinct())
    foreach (var other in cacheRemoves.Where(r => r.Prefix && r.Feature != feature && r.Feature != "" && feature != "" && key != r.Key && key.StartsWith(r.Key, StringComparison.Ordinal)).Select(r => r.Feature).Distinct())
        Warn("cache", $"Features/{other}", $"[CacheRemove(\"{key[..cacheRemoves.First(r => r.Feature == other && key.StartsWith(r.Key)).Key.Length]}\", true)] in {other} also removes {feature}'s \"{key}\" entries: use prefixes that are not each other's start.");

// ---------- query fields: no secrets ----------
var secret = new Regex(@"(?i)password|hash|secret|token|salt|^code$|^otp");
foreach (var (file, text) in code.Where(c => c.Key.EndsWith("QueryFields.cs")))
    foreach (Match m in Regex.Matches(text, @"\.Field\(\s*""([^""]+)""\s*,\s*\w+\s*=>\s*\w+\.([\w!.]+)"))
    {
        string name = m.Groups[1].Value, member = m.Groups[2].Value.Split('.').Last();
        if (secret.IsMatch(name) || secret.IsMatch(member))
            Error("query-fields", Rel(file), $"Field \"{name}\" ({member}) lets clients filter on a secret: a filter can guess it one character at a time.");
    }

// ---------- handlers ----------
var requestTypes = new Dictionary<string, (string File, bool Command, bool Anonymous)>();
foreach (var (file, text) in code)
    foreach (Match m in Regex.Matches(text, @"((?:\[[^\]]*\]\s*)*)public\s+(?:sealed\s+)?(?:class|record)\s+(\w+)[^{;]*?:\s*([^{]+)"))
    {
        string bases = m.Groups[3].Value;
        bool command = Regex.IsMatch(bases, @"\bICommand\s*<");
        bool request = command || Regex.IsMatch(bases, @"\bIRequest\b");
        if (request) requestTypes[m.Groups[2].Value] = (file, command, m.Groups[1].Value.Contains("AllowAnonymousRequest"));
    }
// Request handlers only: background job handlers have no transaction behavior and must save themselves.
foreach (var (file, text) in code.Where(c => c.Key.Contains("/Features/") && c.Key.EndsWith("Handler.cs") && c.Value.Contains("IRequestHandler<")))
{
    if (Regex.IsMatch(text, @"\bSaveChanges(Async)?\s*\("))
        Error("handlers", Rel(file), "Calls SaveChanges: commands are saved by the transaction behavior after the handler; a second save breaks the transaction.");

    var handled = Regex.Match(text, @"IRequestHandler<\s*(\w+)");
    if (!handled.Success || !requestTypes.TryGetValue(handled.Groups[1].Value, out var request)) continue;

    if (!request.Command && Regex.IsMatch(text, @"\.(Add|Update|Delete|AddRange|UpdateRange|DeleteRange)Async\s*\("))
        Error("handlers", Rel(file), $"{handled.Groups[1].Value} is not an ICommand but writes: only commands run in the transaction that saves, so this change is lost.");

    bool readsUser = text.Contains("ICurrentUserService");
    if (request.Anonymous && readsUser)
        Warn("handlers", Rel(file), $"{handled.Groups[1].Value} is [AllowAnonymousRequest] but reads the current user: anonymous calls fail or see nothing.");

    if (readsUser && Regex.IsMatch(text, @"\.Filter\(\s*request\.Filter\s*\)"))
        Warn("handlers", Rel(file), "Reads the current user but passes the client's filter without a scope: use Fields.Filter(request.Filter, x => x.UserId == userId) so an 'or' cannot widen it.");
}

// ---------- report ----------
if (findings.Count == 0)
{
    Console.WriteLine($"IronNet check: no problems in {root}");
    return 0;
}
foreach (var group in findings.GroupBy(f => f.Check))
{
    Console.WriteLine($"\n## {group.Key}");
    foreach (var f in group.OrderBy(f => f.Level).ThenBy(f => f.Where))
        Console.WriteLine($"  {f.Level}: {f.Where}: {f.Message}");
}
int errors = findings.Count(f => f.Level == "error"), warnings = findings.Count - errors;
Console.WriteLine($"\nIronNet check: {errors} error(s), {warnings} warning(s).");
return errors > 0 ? 1 : 0;
