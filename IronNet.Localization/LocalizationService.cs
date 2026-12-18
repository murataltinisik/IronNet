using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Options;

namespace IronNet.Localization;

/// <summary>
/// JSON file based translations. The set of languages is fixed at startup
/// from the files that exist, so a language code coming from a request
/// (Accept-Language) can only ever select one of those files: it is never
/// used to build a file path, and unknown codes do not allocate anything.
/// </summary>
public partial class LocalizationService : ILocalizationService
{
    private readonly string _defaultLanguage;
    private readonly FrozenDictionary<string, Lazy<FrozenDictionary<string, string>>> _languages;
    private static readonly AsyncLocal<string?> _currentLocale = new();

    public LocalizationService(IOptions<LocalizationOptions> options)
    {
        _defaultLanguage = Normalize(options.Value.DefaultLanguage) ?? "en";

        string? directory = ResolveDirectory(options.Value.LanguageFilesPath);
        var languages = new Dictionary<string, Lazy<FrozenDictionary<string, string>>>(StringComparer.OrdinalIgnoreCase);

        if (directory is not null)
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.json"))
            {
                string? code = Normalize(Path.GetFileNameWithoutExtension(file));
                if (code is null) continue;

                // Lazy: a language's file is parsed the first time it is used.
                languages[code] = new Lazy<FrozenDictionary<string, string>>(() => Load(file));
            }
        }

        _languages = languages.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public string CurrentLocale => _currentLocale.Value ?? _defaultLanguage;

    /// <summary>All languages that have a translation file.</summary>
    public IReadOnlyCollection<string> SupportedLanguages => _languages.Keys;

    public bool IsSupported(string language)
        => Normalize(language) is { } code && _languages.ContainsKey(code);

    /// <summary>Unsupported or malformed codes fall back to the default language.</summary>
    public void SetLocale(string language)
        => _currentLocale.Value = IsSupported(language) ? Normalize(language) : _defaultLanguage;

    public string Translate(string key, string language, params object[] args)
    {
        string? template = Lookup(Normalize(language) ?? _defaultLanguage, key)
                           ?? Lookup(_defaultLanguage, key);

        if (template is null) return key;
        if (args.Length == 0) return template;

        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            // A translator broke a placeholder ("{0" or "{1}" with one argument):
            // show the unformatted text rather than turning the response into a 500.
            return template;
        }
    }

    public string Translate(string key, params object[] args)
    {
        return Translate(key, CurrentLocale, args);
    }

    private string? Lookup(string language, string key)
        => _languages.TryGetValue(language, out var translations)
           && translations.Value.TryGetValue(key, out var value)
            ? value
            : null;

    private static FrozenDictionary<string, string> Load(string filePath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(filePath), new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });

        var flattened = new Dictionary<string, string>();
        Flatten(document.RootElement, prefix: string.Empty, flattened);
        return flattened.ToFrozenDictionary();
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> result)
    {
        foreach (var property in element.EnumerateObject())
        {
            string key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";

            switch (property.Value.ValueKind)
            {
                case JsonValueKind.Object:
                    Flatten(property.Value, key, result);
                    break;
                case JsonValueKind.String:
                    result[key] = property.Value.GetString() ?? string.Empty;
                    break;
                case JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                    // GetString() throws for these; keep their literal text.
                    result[key] = property.Value.GetRawText();
                    break;
                // Arrays and nulls carry no translatable text.
            }
        }
    }

    private static string? ResolveDirectory(string path)
    {
        if (Path.IsPathRooted(path)) return Directory.Exists(path) ? path : null;

        string fromWorkingDirectory = Path.GetFullPath(path);
        if (Directory.Exists(fromWorkingDirectory)) return fromWorkingDirectory;

        string fromBaseDirectory = Path.Combine(AppContext.BaseDirectory, path);
        return Directory.Exists(fromBaseDirectory) ? fromBaseDirectory : null;
    }

    /// <summary>"tr", "en-US", "zh-Hans" → lower-case code; anything else (paths, scripts, garbage) → null.</summary>
    private static string? Normalize(string? language)
        => !string.IsNullOrWhiteSpace(language) && LanguageCode().IsMatch(language.Trim())
            ? language.Trim().ToLowerInvariant()
            : null;

    [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})?$")]
    private static partial Regex LanguageCode();
}
