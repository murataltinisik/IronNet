using FluentValidation;
using IronNet.Behaviors.Validation;
using IronNet.Localization;
using Microsoft.Extensions.Options;
using IronNet.Turkiye;
using Xunit;

namespace IronNet.Tests;

/// <summary>Shares FluentValidation's static options with the validation localization tests.</summary>
[Collection(nameof(ValidatorGlobals))]
public class TurkiyeTests
{
    [Theory]
    [InlineData("10000000146", true)]
    [InlineData("10000000147", false)]   // wrong last check digit
    [InlineData("10000000156", false)]   // wrong tenth digit
    [InlineData("01000000146", false)]   // starts with 0
    [InlineData("11111111111", false)]
    [InlineData("1000000014", false)]
    [InlineData("1000000014a", false)]
    [InlineData(null, false)]
    public void Tckn(string? value, bool valid) => Assert.Equal(valid, TurkishIds.IsValidTckn(value));

    [Fact]
    public void Vkn_check_digit_is_GIBs()
    {
        // The check digit of every prefix is unique: exactly one of the ten endings is valid.
        foreach (string prefix in new[] { "123456789", "000000000", "987654321", "311111111" })
            Assert.Single(Enumerable.Range(0, 10), d => TurkishIds.IsValidVkn(prefix + d));

        Assert.True(TurkishIds.IsValidVkn("1234567890"));   // 1..9 → check digit 0
        Assert.False(TurkishIds.IsValidVkn("1234567891"));
        Assert.False(TurkishIds.IsValidVkn("123456789"));
        Assert.Equal("VKN", TurkishIds.TaxNumberScheme("1234567890"));
        Assert.Equal("TCKN", TurkishIds.TaxNumberScheme("10000000146"));
        Assert.Null(TurkishIds.TaxNumberScheme("42"));
    }

    [Theory]
    [InlineData("TR330006100519786457841326", true)]
    [InlineData("tr33 0006 1005 1978 6457 8413 26", true)]
    [InlineData("TR330006100519786457841327", false)]  // checksum
    [InlineData("TR33000610051978645784132", false)]   // length
    [InlineData("TR320006110519786457841326", false)]  // reserved digit must be 0
    [InlineData("DE89370400440532013000", true)]       // other countries: mod 97 only
    [InlineData("GB82WEST12345698765432", true)]
    [InlineData("", false)]
    public void Ibans(string value, bool valid) => Assert.Equal(valid, Iban.IsValid(value));

    [Fact]
    public void Iban_helpers()
    {
        Assert.Equal("TR33 0006 1005 1978 6457 8413 26", Iban.Format("tr330006100519786457841326"));
        Assert.Equal("00061", Iban.TurkishBankCode("TR330006100519786457841326"));
        Assert.Null(Iban.TurkishBankCode("DE89370400440532013000"));
        Assert.False(Iban.IsValidTurkish("DE89370400440532013000"));
    }

    [Theory]
    [InlineData("0532 123 45 67", true)]
    [InlineData("+90 (532) 123 45 67", true)]
    [InlineData("5321234567", true)]
    [InlineData("0212 123 45 67", false)]   // landline
    [InlineData("0532 123 45", false)]
    [InlineData("0532abc4567", false)]
    public void Mobiles(string value, bool valid) => Assert.Equal(valid, TurkishPhones.IsValidMobile(value));

    [Theory]
    [InlineData("34 ABC 123", true)]
    [InlineData("06 a 1234", true)]
    [InlineData("35AB1234", true)]
    [InlineData("82 ABC 123", false)]
    [InlineData("00 A 1234", false)]
    [InlineData("34 ABCD 12", false)]
    [InlineData("34 AB 12", false)]
    [InlineData("34 123", false)]
    public void Plates(string value, bool valid) => Assert.Equal(valid, LicensePlates.IsValid(value));

    [Fact]
    public void Provinces_by_code_and_name()
    {
        Assert.Equal(81, Provinces.All.Count);
        Assert.Equal("İstanbul", Provinces.Find(34)!.Name);
        Assert.Equal("Düzce", Provinces.Find(81)!.Name);
        Assert.Null(Provinces.Find(82));
        Assert.Equal(63, Provinces.Find("SANLIURFA")!.Code);
        Assert.Equal(34, Provinces.Find("istanbul")!.Code);
        Assert.Equal(76, Provinces.Find("Iğdır")!.Code);
        Assert.Null(Provinces.Find("Atlantis"));
        Assert.Equal("34 ABC 123", LicensePlates.Format("34abc123"));
    }

    [Theory]
    [InlineData(0, "sıfır")]
    [InlineData(1, "bir")]
    [InlineData(10, "on")]
    [InlineData(100, "yüz")]
    [InlineData(101, "yüz bir")]
    [InlineData(1000, "bin")]
    [InlineData(1001, "bin bir")]
    [InlineData(2000, "iki bin")]
    [InlineData(11000, "on bir bin")]
    [InlineData(1234, "bin iki yüz otuz dört")]
    [InlineData(1000000, "bir milyon")]
    [InlineData(1001000, "bir milyon bin")]
    [InlineData(2500300, "iki milyon beş yüz bin üç yüz")]
    [InlineData(-45, "eksi kırk beş")]
    public void Number_words(long n, string words) => Assert.Equal(words, TurkishNumberWords.ToWords(n));

    [Fact]
    public void Amount_words()
    {
        Assert.Equal("bin iki yüz otuz dört Türk lirası elli kuruş", TurkishNumberWords.Amount(1234.50m));
        Assert.Equal("elli kuruş", TurkishNumberWords.Amount(0.5m));
        Assert.Equal("sıfır Türk lirası", TurkishNumberWords.Amount(0m));
        Assert.Equal("on ABD doları beş sent", TurkishNumberWords.Amount(10.049m + 0.001m, "USD"));
        Assert.Equal("bir Türk lirası", TurkishNumberWords.Amount(0.995m));
        Assert.Equal("YALNIZ BİN TÜRK LİRASI", TurkishNumberWords.InvoiceLine(1000));
    }

    private sealed class Customer
    {
        public string? IdentityNumber { get; set; }
        public string? TaxNumber { get; set; }
        public string? Iban { get; set; }
        public string? Phone { get; set; }
        public string? Plate { get; set; }
        public string? City { get; set; }
    }

    private sealed class CustomerValidator : AbstractValidator<Customer>
    {
        public CustomerValidator()
        {
            RuleFor(x => x.IdentityNumber).Tckn();
            RuleFor(x => x.TaxNumber).TaxNumber();
            RuleFor(x => x.Iban).Iban();
            RuleFor(x => x.Phone).TurkishMobile();
            RuleFor(x => x.Plate).LicensePlate();
            RuleFor(x => x.City).Province();
        }
    }

    [Fact]
    public void FluentValidation_rules()
    {
        var validator = new CustomerValidator();
        Assert.True(validator.Validate(new Customer()).IsValid);   // empty values are left to NotEmpty
        Assert.True(validator.Validate(new Customer
        {
            IdentityNumber = "10000000146", TaxNumber = "1234567890", Iban = "TR33 0006 1005 1978 6457 8413 26",
            Phone = "0532 123 45 67", Plate = "34 ABC 123", City = "Ankara"
        }).IsValid);

        var result = validator.Validate(new Customer
        {
            IdentityNumber = "12345678901", TaxNumber = "1", Iban = "DE89370400440532013000",
            Phone = "0212 123 45 67", Plate = "99 X 1", City = "Atlantis"
        });
        Assert.Equal(6, result.Errors.Count);
        var tckn = result.Errors.Single(e => e.PropertyName == "IdentityNumber");
        Assert.Equal("TcknValidator", tckn.ErrorCode);
        Assert.Equal("'Identity Number' is not a valid Turkish identity number.", tckn.ErrorMessage);
    }

    [Fact]
    public void Messages_come_from_the_language_files()
    {
        string lang = Directory.CreateTempSubdirectory("ironnet-turkiye").FullName;
        File.WriteAllText(Path.Combine(lang, "tr.json"), """
        { "Validation": { "TcknValidator": "{PropertyName} geçerli bir T.C. kimlik numarası değil.", "Properties": { "IdentityNumber": "Kimlik no" } } }
        """);
        var localization = new LocalizationService(Options.Create(new LocalizationOptions { LanguageFilesPath = lang, DefaultLanguage = "tr" }));
        var manager = ValidatorOptions.Global.LanguageManager;
        var resolver = ValidatorOptions.Global.DisplayNameResolver;
        try
        {
            ValidationLocalization.Apply(localization);
            localization.SetLocale("tr");
            var errors = new CustomerValidator().Validate(new Customer { IdentityNumber = "1", Plate = "1" }).Errors;
            Assert.Equal("Kimlik no geçerli bir T.C. kimlik numarası değil.", errors.Single(e => e.PropertyName == "IdentityNumber").ErrorMessage);
            // No translation: the English default stays.
            Assert.Equal("'Plate' is not a valid licence plate.", errors.Single(e => e.PropertyName == "Plate").ErrorMessage);
        }
        finally
        {
            ValidatorOptions.Global.LanguageManager = manager;
            ValidatorOptions.Global.DisplayNameResolver = resolver;
            Directory.Delete(lang, true);
        }
    }
}
