using System.Collections.Concurrent;
using System.Text.Json;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.Options;

namespace IronNet.Localization;

/// <summary>
/// Provides key-based translation lookup backed by per-language JSON
/// files (e.g. "tr.json", "en.json") loaded from a configured directory.
/// Files are loaded once and cached in memory for the lifetime of the
/// application.
/// </summary>
public class LocalizationService : ILocalizationService
{
    private readonly string _defaultLanguage;

    // Caches each language's key-value pairs after first load, avoiding
    // repeated disk reads and JSON parsing on every translation lookup.
    private readonly ConcurrentDictionary<string, Dictionary<string, string>> _cache = new();

    private readonly string _languageFilesPath;

    // AsyncLocal ensures each request (and its async call chain) sees its
    // own value, even though LocalizationService itself is registered as
    // a Singleton — a plain field here would leak one request's language
    // into every other concurrent request.
    private static readonly AsyncLocal<string?> _currentLocale = new();
    
    public LocalizationService(IOptions<LocalizationOptions> options)
    {
        _languageFilesPath = options.Value.LanguageFilesPath;
        _defaultLanguage = options.Value.DefaultLanguage;
    }
    
    public string CurrentLocale => _currentLocale.Value ?? _defaultLanguage;

    public void SetLocale(string language) => _currentLocale.Value = language;

    public string Translate(string key, string language, params object[] args)
    {
        var translations = LoadLanguage(language);

        // Fall back to the default language if the key is missing from
        // the requested language's file (e.g. an untranslated new key).
        if (!translations.TryGetValue(key, out var template) && language != _defaultLanguage)
        {
            translations = LoadLanguage(_defaultLanguage);
            translations.TryGetValue(key, out template);
        }

        // If still not found in any language, return the key itself so
        // the caller sees something meaningful rather than a blank string.
        if (template is null)
        {
            return key;
        }

        return args.Length > 0 ? string.Format(template, args) : template;
    }

    public string Translate(string key, params object[] args)
    {
        // Without an explicit language, use the configured default.
        // A future enhancement could resolve this from the current
        // request's culture instead.
        return Translate(key, _defaultLanguage, args);
    }

    private Dictionary<string, string> LoadLanguage(string language)
    {
        return _cache.GetOrAdd(language, lang =>
        {
            string filePath = Path.Combine(_languageFilesPath, $"{lang}.json");

            if (!File.Exists(filePath))
                return new Dictionary<string, string>();

            string json = File.ReadAllText(filePath);
            using var document = JsonDocument.Parse(json);

            var flattened = new Dictionary<string, string>();
            Flatten(document.RootElement, prefix: string.Empty, flattened);

            return flattened;
        });
    }
    
    /// <summary>
    /// Recursively flattens a nested JSON object into a single-level
    /// dictionary, joining nested keys with a dot (e.g. "Messages.User"),
    /// allowing translation keys to mirror the JSON file's structure.
    /// </summary>
    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> result)
    {
        foreach (var property in element.EnumerateObject())
        {
            string key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}.{property.Name}";

            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                // Recurse into nested objects, building up the dotted key path
                Flatten(property.Value, key, result);
            }
            else
            {
                result[key] = property.Value.GetString() ?? string.Empty;
            }
        }
    }
}