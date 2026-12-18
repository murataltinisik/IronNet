using System.Collections.Concurrent;
using IronNet.Core.Interfaces;

namespace IronNet.Testing;

/// <summary>
/// Translations from a dictionary instead of language files. A key without a
/// text comes back as the key itself, exactly like the real service, so a test
/// can assert on keys ("Exceptions.User.NotFound") without any translation set up.
/// </summary>
public sealed class TestLocalization : ILocalizationService
{
    private readonly ConcurrentDictionary<(string Language, string Key), string> _texts = new();
    private readonly AsyncLocal<string?> _locale = new();

    public TestLocalization(string defaultLanguage = "en") => DefaultLanguage = defaultLanguage;

    public string DefaultLanguage { get; }
    public string CurrentLocale => _locale.Value ?? DefaultLanguage;

    public void SetLocale(string language) => _locale.Value = language;

    /// <summary>Adds or replaces a text; <paramref name="language"/> defaults to <see cref="DefaultLanguage"/>.</summary>
    public TestLocalization Add(string key, string text, string? language = null)
    {
        _texts[(language ?? DefaultLanguage, key)] = text;
        return this;
    }

    public string Translate(string key, string language, params object[] args)
    {
        if (!_texts.TryGetValue((language, key), out var template) && !_texts.TryGetValue((DefaultLanguage, key), out template))
            return key;
        return args.Length == 0 ? template : string.Format(template, args);
    }

    public string Translate(string key, params object[] args) => Translate(key, CurrentLocale, args);
}
