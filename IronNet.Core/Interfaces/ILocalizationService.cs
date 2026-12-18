namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for retrieving localized text by key, supporting
/// multiple languages and parameterized (format string) translations.
/// </summary>
public interface ILocalizationService
{
    /// <summary>
    /// Gets the language code currently in effect for the current
    /// request/scope (e.g. "tr", "en"), used by the single-argument
    /// <see cref="Translate(string, object[])"/> overload. Defaults to
    /// the service's configured default language until explicitly set.
    /// </summary>
    string CurrentLocale { get; }

    /// <summary>
    /// Sets the language code to use for the current request/scope,
    /// overriding the default. Typically called once per request by
    /// middleware that resolves the client's preferred language (e.g.
    /// from the Accept-Language header).
    /// </summary>
    void SetLocale(string language);
    
    /// <summary>
    /// Translates the given key into the specified language, optionally
    /// substituting the provided arguments into the translation
    /// (using standard composite formatting, e.g. "{0}").
    /// </summary>
    /// <param name="key">The translation key (e.g. "Welcome_Message").</param>
    /// <param name="language">The target language code (e.g. "tr", "en").</param>
    /// <param name="args">Optional values to substitute into the translation.</param>
    /// <returns>
    /// The translated, formatted text, or the key itself if no translation
    /// is found for the given language.
    /// </returns>
    string Translate(string key, string language, params object[] args);

    /// <summary>
    /// Translates the given key using the current request's language
    /// (resolved from context, e.g. Accept-Language header or user preference).
    /// </summary>
    string Translate(string key, params object[] args);

    /// <summary>
    /// Whether a translation file exists for the language (e.g. "tr", "en").
    /// RequestLocalizationMiddleware uses it to pick the first supported
    /// language from Accept-Language instead of trusting the header.
    /// The default body accepts everything, for older implementations.
    /// </summary>
    bool IsSupported(string language) => true;
}
