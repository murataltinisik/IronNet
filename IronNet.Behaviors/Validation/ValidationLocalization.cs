using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Resources;
using FluentValidation.Results;
using IronNet.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Behaviors.Validation;

/// <summary>
/// FluentValidation's built-in messages ("'Name' must not be empty.") taken
/// from the application's language files first: key "Validation.{Validator}",
/// e.g. "Validation.NotEmptyValidator": "{PropertyName} boş olamaz.". Keys the
/// files do not have fall back to FluentValidation's own translation for the
/// request's language (it ships Turkish, German, French… already), then English.
/// The language is the request's (ILocalizationService.CurrentLocale), not the
/// server thread's culture.
/// </summary>
public sealed class IronNetLanguageManager(ILocalizationService localization) : LanguageManager
{
    /// <summary>Prefix of the language keys that override FluentValidation's messages.</summary>
    public const string KeyPrefix = "Validation.";

    public override string GetString(string key, CultureInfo? culture = null)
    {
        string language = culture?.Name is { Length: > 0 } name ? name : localization.CurrentLocale;

        string fullKey = KeyPrefix + key;
        string translated = localization.Translate(fullKey, language);
        if (!string.IsNullOrEmpty(translated) && translated != fullKey) return translated;

        return base.GetString(key, culture ?? CultureFor(language));
    }

    /// <summary>A culture for FluentValidation's own resources; an unknown code falls back to English.</summary>
    private static CultureInfo CultureFor(string language)
    {
        try
        {
            return CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }
}

/// <summary>
/// Validation messages and property names in the request's language. Turn it
/// on once at startup with <c>app.Services.UseIronNetValidationLocalization()</c>.
/// </summary>
public static partial class ValidationLocalization
{
    /// <summary>Language key prefix for display names: "Validation.Properties.Email" or "Validation.Properties.CreateUserCommand.Email".</summary>
    public const string PropertyPrefix = "Validation.Properties.";

    /// <summary>
    /// Installs <see cref="IronNetLanguageManager"/> and a display name resolver
    /// that reads property names from the language files. FluentValidation keeps
    /// these in static options, so this affects every validator in the process;
    /// the localization service itself picks the language per request.
    /// </summary>
    public static IServiceProvider UseIronNetValidationLocalization(this IServiceProvider services)
    {
        Apply(services.GetRequiredService<ILocalizationService>());
        return services;
    }

    /// <summary>Same as <see cref="UseIronNetValidationLocalization"/> for code that already holds the service (tests, tools).</summary>
    public static void Apply(ILocalizationService localization)
    {
        ValidatorOptions.Global.LanguageManager = new IronNetLanguageManager(localization);

        // Without a key the default resolver runs ("FirstName" → "First Name").
        ValidatorOptions.Global.DisplayNameResolver = (type, member, _) =>
        {
            if (member is null) return null;
            return Lookup(localization, PropertyPrefix + type.Name + "." + member.Name)
                   ?? Lookup(localization, PropertyPrefix + member.Name);
        };
    }

    /// <summary>
    /// Turns a failure whose message is a language key (<c>.WithMessage("Validation.Product.PriceTooLow")</c>)
    /// into the translated text, filling {PropertyName}, {PropertyValue},
    /// {ComparisonValue} and the other placeholders FluentValidation knows for
    /// that rule. Messages that are not keys, or have no translation, are kept.
    /// </summary>
    public static ValidationFailure Translate(ValidationFailure failure, ILocalizationService localization)
    {
        string message = failure.ErrorMessage;
        if (string.IsNullOrEmpty(message) || !LanguageKey().IsMatch(message)) return failure;

        string? template = Lookup(localization, message);
        if (template is null) return failure;

        IDictionary<string, object>? values = failure.FormattedMessagePlaceholderValues;
        failure.ErrorMessage = values is null || values.Count == 0
            ? template
            : Placeholder().Replace(template, match =>
                values.TryGetValue(match.Groups[1].Value, out var value) && value is not null
                    ? Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty
                    : match.Value);
        return failure;
    }

    private static string? Lookup(ILocalizationService localization, string key)
    {
        string text = localization.Translate(key);
        return string.IsNullOrEmpty(text) || text == key ? null : text;
    }

    /// <summary>"Area.Sub.Key": dotted words without spaces, so ordinary sentences are never looked up.</summary>
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)+$")]
    private static partial Regex LanguageKey();

    [GeneratedRegex(@"\{([A-Za-z]+)(?::[^}]*)?\}")]
    private static partial Regex Placeholder();
}
