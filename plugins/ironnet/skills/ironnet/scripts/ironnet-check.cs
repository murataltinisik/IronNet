// Checks an IronNet Web API solution for mistakes that compile but fail at run time.
//
//   dotnet run ironnet-check.cs -- <solution folder> [--client <IronNet Client folder>]
//
// The Client is found by itself when it is in or next to the solution folder.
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
var langKeys = new Dictionary<string, Dictionary<string, string>>();
foreach (string file in langFiles)
{
    var keys = new Dictionary<string, string>(StringComparer.Ordinal);
    void Walk(JsonElement e, string prefix)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject()) Walk(p.Value, prefix == "" ? p.Name : $"{prefix}.{p.Name}");
        else keys[prefix] = e.ValueKind == JsonValueKind.String ? e.GetString()! : e.ToString();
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
    var withoutArgs = new Dictionary<string, string>();
    foreach (var (file, text) in code)
        foreach (Match m in Regex.Matches(text, @"(Format\(\s*)?[\w.]*\.Translate\(\s*""([A-Za-z0-9_.]+)""\s*([,)])"))
        {
            used.TryAdd(m.Groups[2].Value, file);
            // string.Format(Translate("key"), x) fills the placeholders itself.
            if (m.Groups[3].Value == ")" && !m.Groups[1].Success) withoutArgs.TryAdd(m.Groups[2].Value, file);
        }
    foreach (var (key, file) in used.OrderBy(k => k.Key, StringComparer.Ordinal))
    {
        var missing = langKeys.Where(l => !l.Value.ContainsKey(key)).Select(l => Path.GetFileName(l.Key)).ToList();
        if (missing.Count > 0)
            Error("language", Rel(file), $"Key \"{key}\" is missing from {string.Join(", ", missing)}: users see the key instead of a message.");
        else if (withoutArgs.ContainsKey(key) && langKeys.Values.Any(l => Regex.IsMatch(l[key], @"\{\d+\}")))
            Error("language", Rel(withoutArgs[key]), $"\"{key}\" has a {{0}} placeholder but Translate gets no argument: users see \"{{0}}\". Pass the value: Translate(\"{key}\", value).");
    }
    // A value that names another key is shown as that name: Translate does not follow it.
    foreach (var (file, keys) in langKeys)
        foreach (var (key, value) in keys.OrderBy(k => k.Key, StringComparer.Ordinal))
            if (value != key && keys.ContainsKey(value))
                Error("language", Rel(file), $"\"{key}\" is \"{value}\": Translate does not follow keys, users see that name. Copy the text.");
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

// ---------- requests: validators, permissions that fit, commands that clear the cache ----------
string[] writeActions = ["Create", "Update", "Delete", "Restore"];
var cachedFeatures = new HashSet<string>(code.Where(c => Regex.IsMatch(c.Value, @"\[Cacheable\(")).Select(c => Feature(c.Key)).Where(f => f != ""));
foreach (var (name, (file, isCommand, anonymous)) in requestTypes)
{
    if (!Rel(file).Contains("Features/")) continue;
    string text = code[file];
    var decl = Regex.Match(text, $@"((?:\[[^\]]*\]\s*)*)public\s+(?:sealed\s+)?(?:class|record)\s+{name}\b[^{{;]*(\{{.*)", RegexOptions.Singleline);
    string attrs = decl.Groups[1].Value;
    if (isCommand)
    {
        bool hasProperties = Regex.IsMatch(decl.Groups[2].Value, @"public\s+[\w<>?,\[\] ]+\s+\w+\s*\{\s*get;");
        bool validated = code.Values.Any(t => Regex.IsMatch(t, $@"AbstractValidator<\s*{name}\s*>"));
        if (hasProperties && !validated)
            Warn("requests", Rel(file), $"{name} has no validator: its input reaches the handler unchecked.");
        // Only when the handler writes through the feature's own repository: a command that just
        // sends a code changes nothing the feature's lists show.
        string singular = Regex.Replace(Feature(file), "(ies|s)$", m => m.Value == "ies" ? "y" : "");
        string folderHandler = code.FirstOrDefault(c => Path.GetDirectoryName(c.Key) == Path.GetDirectoryName(file) && c.Key.EndsWith("Handler.cs")).Value ?? "";
        bool writesOwn = Regex.IsMatch(folderHandler, $@"I{singular}Repository\b") && Regex.IsMatch(folderHandler, @"\.(Add|Update|Delete|AddRange|UpdateRange|DeleteRange)Async\s*\(");
        if (cachedFeatures.Contains(Feature(file)) && writesOwn && !attrs.Contains("[CacheRemove") && !anonymous)
            Warn("requests", Rel(file), $"{name} changes {Feature(file)}, whose lists are cached, but clears no cache: add [CacheRemove(\"{Feature(file)}\", true)].");
    }
    else
        foreach (string permission in Regex.Matches(attrs, @"\[RequirePermission\(([^)]*)\)\]").SelectMany(m => Literals(m.Groups[1].Value)))
            if (writeActions.Contains(permission.Split('.').Last()))
                Warn("requests", Rel(file), $"The query {name} asks for the write permission \"{permission}\": use {permission[..permission.LastIndexOf('.')]}.List (lists) or .Read (one record).");
}

// ---------- lists: a GetPaginate over the database takes the client's filter and sort ----------
// Only lists that return PaginateResponse (EF-backed); a list built elsewhere (sessions in Redis) has no QueryFields.
foreach (var (name, (file, isCommand, _)) in requestTypes)
{
    if (isCommand || !name.StartsWith("GetPaginate") || !Rel(file).Contains("Features/")) continue;
    string bases = Regex.Match(code[file], $@"(?:class|record)\s+{name}\b([^{{;]*)").Groups[1].Value;
    if (!bases.Contains("PaginateResponse<")) continue;
    if (!Regex.IsMatch(bases, @"\bIFilterableRequest\b"))
    {
        Warn("lists", Rel(file), $"{name} is not IFilterableRequest: the list cannot be filtered or sorted. Add it, a {{E}}QueryFields and Fields.Filter / Fields.Sort in the handler.");
        continue;
    }
    string? handler = code.FirstOrDefault(c => c.Key.EndsWith("Handler.cs") && Regex.IsMatch(c.Value, $@"IRequestHandler<\s*{name}\b")).Value;
    if (handler is null) continue;
    if (!Regex.IsMatch(handler, @"request\.Filter\b"))
        Warn("lists", Rel(file), $"The handler of {name} ignores request.Filter: the client's filter is accepted and silently dropped.");
    if (!Regex.IsMatch(handler, @"request\.Sort\b"))
        Warn("lists", Rel(file), $"The handler of {name} ignores request.Sort: the client's sort is accepted and silently dropped.");
}

// ---------- controllers: every action documented (OpenAPI, Scalar and the Client generator read it) ----------
foreach (var (file, text) in sources.Where(s => s.Key.EndsWith("Controller.cs") && Rel(s.Key).Contains("Controllers/")))
{
    var lines = text.Split('\n');
    for (int i = 0; i < lines.Length; i++)
    {
        if (!Regex.IsMatch(lines[i], @"^\s*\[Http(Get|Post|Put|Patch|Delete)\b")) continue;
        int j = i - 1;
        while (j >= 0 && lines[j].TrimStart().StartsWith('[')) j--;
        if (j < 0 || !lines[j].TrimStart().StartsWith("///"))
        {
            var action = lines.Skip(i).Select(l => Regex.Match(l, @"public\s+async\s+[^(]*?\s(\w+)\s*\(")).FirstOrDefault(m => m.Success);
            Warn("controllers", Rel(file), $"Action {action?.Groups[1].Value ?? $"at line {i + 1}"} has no XML comment: OpenAPI shows it without a summary or response codes.");
        }
    }
}

// ---------- migrations: entities the model snapshot does not know ----------
var snapshot = Directory.EnumerateFiles(root, "*ModelSnapshot.cs", SearchOption.AllDirectories).FirstOrDefault(f => !Rel(f).Split('/').Any(p => p is "bin" or "obj"));
if (snapshot is not null)
{
    string snap = File.ReadAllText(snapshot);
    foreach (var (file, text) in code)
        foreach (Match m in Regex.Matches(text, @"public\s+(?:sealed\s+)?class\s+(\w+)\s*:\s*Entity<"))
            if (!snap.Contains($".{m.Groups[1].Value}\"") && code.Values.Any(t => Regex.IsMatch(t, $@"DbSet<\s*{m.Groups[1].Value}\s*>")))
                Warn("migrations", Rel(file), $"{m.Groups[1].Value} is in the DbContext but in no migration: dotnet ef migrations add Add{m.Groups[1].Value}.");
}

// ---------- the IronNet Client, when one is next to the API ----------
string? clientDir = args.SkipWhile(a => a != "--client").Skip(1).FirstOrDefault();
clientDir ??= new[] { root, Path.GetDirectoryName(root) ?? root }
    .SelectMany(d => Directory.Exists(d) ? Directory.EnumerateDirectories(d) : [])
    .FirstOrDefault(d => Directory.Exists(Path.Combine(d, "src", "api", "endpoints")));
if (clientDir is not null && Directory.Exists(Path.Combine(clientDir, "src")))
{
    string src = Path.Combine(clientDir, "src");
    string CRel(string f) => "client/" + Path.GetRelativePath(src, f).Replace('\\', '/');
    var tsFiles = Directory.EnumerateFiles(src, "*.ts*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);

    // Texts: every t('key') and menu label must exist in the base language file (the others are typed against it).
    string? baseLang = tsFiles.Keys.FirstOrDefault(f => Rel(f).EndsWith("i18n/tr.ts")) ?? tsFiles.Keys.FirstOrDefault(f => Rel(f).EndsWith("i18n/en.ts"));
    if (baseLang is not null)
    {
        var textKeys = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        foreach (string raw in tsFiles[baseLang].Split('\n'))
        {
            string line = Regex.Replace(raw, @"'(?:[^'\\]|\\.)*'|""(?:[^""\\]|\\.)*""|`[^`]*`", "''");
            foreach (Match m in Regex.Matches(line, @"([A-Za-z_]\w*)\s*:\s*(\{|'')|(\})"))
            {
                if (m.Groups[3].Success) { if (path.Count > 0) path.RemoveAt(path.Count - 1); continue; }
                if (m.Groups[2].Value == "{") path.Add(m.Groups[1].Value);
                else textKeys.Add(string.Join('.', path.Append(m.Groups[1].Value)));
            }
        }
        var reported = new HashSet<(string, string)>();
        foreach (var (file, text) in tsFiles.Where(t => !t.Key.Contains($"{Path.DirectorySeparatorChar}i18n{Path.DirectorySeparatorChar}")))
            foreach (Match m in Regex.Matches(text, @"\bt\(\s*'([A-Za-z][\w]*(?:\.[\w]+)+)'|\blabel:\s*'([a-z]\w*\.[\w.]+)'"))
            {
                string key = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                if (!textKeys.Contains(key) && !textKeys.Any(k => k.StartsWith(key + ".", StringComparison.Ordinal)) && reported.Add((file, key)))
                    Error("client", CRel(file), $"Text \"{key}\" is not in {Path.GetFileName(baseLang)}: the screen shows the key.");
            }
    }

    // Permissions the Client checks must exist on the API, or the menu entry or button never shows.
    foreach (var (file, text) in tsFiles)
        foreach (Match m in Regex.Matches(text, @"permission:\s*'([\w]+\.[\w]+)'"))
            if (seedFiles.Count > 0 && !seed.Contains($"\"{m.Groups[1].Value}\""))
                Error("client", CRel(file), $"Permission \"{m.Groups[1].Value}\" is not seeded on the API: nobody sees this entry.");

    // Endpoints: the Client's calls and the API's controllers.
    var controllers = sources.Keys.Where(f => f.EndsWith("Controller.cs") && Rel(f).Contains("Controllers/"))
        .Select(f => Path.GetFileNameWithoutExtension(f)[..^"Controller".Length]).ToList();
    var called = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var (file, text) in tsFiles.Where(t => Rel(t.Key).Contains("/api/endpoints/")))
        foreach (Match m in Regex.Matches(text, @"[`'](/[a-z][\w-]*)"))
        {
            string first = m.Groups[1].Value.TrimStart('/');
            called.Add(first);
            if (controllers.Count > 0 && !controllers.Any(c => c.Equals(first, StringComparison.OrdinalIgnoreCase)))
                Error("client", CRel(file), $"Calls /{first}, but the API has no {first} controller.");
        }
    if (called.Count > 0)
        foreach (string controller in controllers.Where(c => !called.Contains(c)))
            Warn("client", $"Controllers/{controller}Controller.cs", $"The Client calls no {controller} endpoint: add its screen (IronNet Studio: Sync the Client) if users should reach it.");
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
