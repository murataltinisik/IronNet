namespace IronNet.Localization;

/// <summary>
/// Configuration options for <see cref="LocalizationService"/>, bound
/// from the consuming application's configuration (e.g. appsettings.json).
/// </summary>
public class LocalizationOptions
{
    /// <summary>
    /// The directory containing language JSON files (e.g. "tr.json", "en.json").
    /// </summary>
    public string LanguageFilesPath { get; set; } = "lang";

    /// <summary>
    /// The language code to fall back to when no language is explicitly
    /// specified, or when a key is missing from the requested language.
    /// </summary>
    public string DefaultLanguage { get; set; } = "en";
}