using FluentValidation;
using FluentValidation.Resources;
using IronNet.Behaviors;
using IronNet.Behaviors.Validation;
using IronNet.Localization;
using MediatR;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

/// <summary>FluentValidation's options are static: these tests must not run beside others that validate.</summary>
[CollectionDefinition(nameof(ValidatorGlobals), DisableParallelization = true)]
public sealed class ValidatorGlobals;

[Collection(nameof(ValidatorGlobals))]
public sealed class ValidationLocalizationTests : IDisposable
{
    private readonly string _lang = Directory.CreateTempSubdirectory("ironnet-validation").FullName;
    private readonly LocalizationService _localization;
    private readonly ILanguageManager _previousManager = ValidatorOptions.Global.LanguageManager;
    private readonly Func<Type, System.Reflection.MemberInfo, System.Linq.Expressions.LambdaExpression, string?> _previousResolver = ValidatorOptions.Global.DisplayNameResolver;

    public ValidationLocalizationTests()
    {
        File.WriteAllText(Path.Combine(_lang, "tr.json"), """
        {
          "Validation": {
            "NotEmptyValidator": "{PropertyName} alanı zorunludur.",
            "Properties": { "Email": "E-posta", "SignUp": { "Name": "Ad soyad" } },
            "Price": { "TooLow": "{PropertyName} en az {ComparisonValue} olmalı, {PropertyValue} verildi." }
          }
        }
        """);
        File.WriteAllText(Path.Combine(_lang, "en.json"), """{ "Validation": { "Properties": { "Email": "Email address" } } }""");
        _localization = new LocalizationService(Options.Create(new LocalizationOptions { LanguageFilesPath = _lang, DefaultLanguage = "en" }));
        ValidationLocalization.Apply(_localization);
    }

    public class SignUp : IRequest<string>
    {
        public string Name { get; set; } = "";
        public string Email { get; set; } = "";
        public decimal Price { get; set; }
        public int Age { get; set; }
    }

    private sealed class SignUpValidator : AbstractValidator<SignUp>
    {
        public SignUpValidator()
        {
            RuleFor(x => x.Name).NotEmpty();
            RuleFor(x => x.Email).NotEmpty();
            RuleFor(x => x.Price).GreaterThanOrEqualTo(10).WithMessage("Validation.Price.TooLow");
            RuleFor(x => x.Age).GreaterThan(17).WithMessage("Must be an adult.");
        }
    }

    private async Task<string[]> Errors(string language)
    {
        _localization.SetLocale(language);
        var behavior = new ValidationBehavior<SignUp, string>([new SignUpValidator()], [_localization]);
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            behavior.Handle(new SignUp { Price = 3 }, _ => Task.FromResult("ok"), CancellationToken.None));
        return error.Errors.Select(e => e.ErrorMessage).ToArray();
    }

    [Fact]
    public async Task Messages_and_property_names_come_from_the_language_files()
    {
        string[] messages = await Errors("tr");
        Assert.Equal(
        [
            "Ad soyad alanı zorunludur.",
            "E-posta alanı zorunludur.",
            "Price en az 10 olmalı, 3 verildi.",
            "Must be an adult."
        ], messages);
    }

    [Fact]
    public async Task Missing_keys_fall_back_to_fluentvalidations_own_translation()
    {
        string[] messages = await Errors("en");
        Assert.Equal("'Name' must not be empty.", messages[0]);
        Assert.Equal("'Email address' must not be empty.", messages[1]);
        // No English text for the key: the key is shown rather than nothing.
        Assert.Equal("Validation.Price.TooLow", messages[2]);
    }

    [Fact]
    public void Language_follows_the_request_not_the_thread_culture()
    {
        var manager = new IronNetLanguageManager(_localization);
        _localization.SetLocale("tr");
        Assert.Equal("{PropertyName} alanı zorunludur.", manager.GetString("NotEmptyValidator"));
        // Not in the files: FluentValidation's built-in Turkish.
        Assert.Contains("boş", manager.GetString("EmptyValidator"), StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        ValidatorOptions.Global.LanguageManager = _previousManager;
        ValidatorOptions.Global.DisplayNameResolver = _previousResolver;
        _localization.SetLocale("en");
        Directory.Delete(_lang, recursive: true);
    }
}
