namespace IronNet.Localization;

/// <summary>Bound from "IronNet:Services:Localization".</summary>
public class LocalizationOptions
{
    /// <summary>
    /// Folder holding one "{language}.json" file per language (nested
    /// objects become dotted keys: { "Exceptions": { "X": "..." } } → "Exceptions.X").
    /// A relative path is resolved against the working directory first and the
    /// application's base directory second.
    /// </summary>
    public string LanguageFilesPath { get; set; } = "lang";

    /// <summary>Used when the request asks for nothing supported, and as the fallback for missing keys.</summary>
    public string DefaultLanguage { get; set; } = "en";
}
