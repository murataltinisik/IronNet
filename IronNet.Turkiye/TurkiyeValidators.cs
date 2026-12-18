using FluentValidation;
using FluentValidation.Validators;

namespace IronNet.Turkiye;

/// <summary>
/// FluentValidation rules for Turkish values. Empty values pass (combine with
/// NotEmpty when the field is required), like FluentValidation's own rules.
/// Messages come from the language files under "Validation.{Validator}" (e.g.
/// "Validation.TcknValidator") when UseIronNetValidationLocalization is on,
/// otherwise the English default below is used.
/// </summary>
public static class TurkiyeValidators
{
    /// <summary>A T.C. Kimlik No.</summary>
    public static IRuleBuilderOptions<T, string?> Tckn<T>(this IRuleBuilder<T, string?> rule)
        => rule.SetValidator(new CheckValidator<T>("TcknValidator", TurkishIds.IsValidTckn,
            "'{PropertyName}' is not a valid Turkish identity number."));

    /// <summary>A Vergi Kimlik No (10 digits).</summary>
    public static IRuleBuilderOptions<T, string?> Vkn<T>(this IRuleBuilder<T, string?> rule)
        => rule.SetValidator(new CheckValidator<T>("VknValidator", TurkishIds.IsValidVkn,
            "'{PropertyName}' is not a valid tax number."));

    /// <summary>A VKN or a TCKN, as invoices accept.</summary>
    public static IRuleBuilderOptions<T, string?> TaxNumber<T>(this IRuleBuilder<T, string?> rule)
        => rule.SetValidator(new CheckValidator<T>("TaxNumberValidator", TurkishIds.IsValidTaxNumber,
            "'{PropertyName}' is not a valid tax or identity number."));

    /// <summary>An IBAN; <paramref name="turkishOnly"/> accepts Turkish IBANs only.</summary>
    public static IRuleBuilderOptions<T, string?> Iban<T>(this IRuleBuilder<T, string?> rule, bool turkishOnly = true)
        => rule.SetValidator(new CheckValidator<T>("IbanValidator",
            turkishOnly ? IronNet.Turkiye.Iban.IsValidTurkish : IronNet.Turkiye.Iban.IsValid,
            "'{PropertyName}' is not a valid IBAN."));

    /// <summary>A Turkish mobile number in any common spelling.</summary>
    public static IRuleBuilderOptions<T, string?> TurkishMobile<T>(this IRuleBuilder<T, string?> rule)
        => rule.SetValidator(new CheckValidator<T>("TurkishMobileValidator", TurkishPhones.IsValidMobile,
            "'{PropertyName}' is not a valid mobile phone number."));

    /// <summary>A Turkish vehicle licence plate.</summary>
    public static IRuleBuilderOptions<T, string?> LicensePlate<T>(this IRuleBuilder<T, string?> rule)
        => rule.SetValidator(new CheckValidator<T>("LicensePlateValidator", LicensePlates.IsValid,
            "'{PropertyName}' is not a valid licence plate."));

    /// <summary>The name of one of the 81 provinces.</summary>
    public static IRuleBuilderOptions<T, string?> Province<T>(this IRuleBuilder<T, string?> rule)
        => rule.SetValidator(new CheckValidator<T>("ProvinceValidator", v => Provinces.Find(v) is not null,
            "'{PropertyName}' is not a province of Türkiye."));

    private sealed class CheckValidator<T>(string name, Func<string?, bool> check, string fallback) : PropertyValidator<T, string?>
    {
        public override string Name => name;

        public override bool IsValid(ValidationContext<T> context, string? value)
            => string.IsNullOrEmpty(value) || check(value);

        protected override string GetDefaultMessageTemplate(string errorCode)
        {
            string text = Localized(errorCode, Name);
            return string.IsNullOrEmpty(text) ? fallback : text;
        }
    }
}
