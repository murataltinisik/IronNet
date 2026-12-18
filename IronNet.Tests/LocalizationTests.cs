using IronNet.Localization;
using IronNet.Middleware;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public sealed class LocalizationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ironnet-lang").FullName;
    private readonly LocalizationService _service;

    public LocalizationTests()
    {
        string lang = Directory.CreateDirectory(Path.Combine(_root, "lang")).FullName;
        File.WriteAllText(Path.Combine(lang, "en.json"), """{ "Greeting": { "Hello": "Hello {0}" }, "Count": 3 }""");
        File.WriteAllText(Path.Combine(lang, "tr.json"), """{ "Greeting": { "Hello": "Merhaba {0}" } }""");
        // A file outside the language folder that a traversal would try to reach.
        File.WriteAllText(Path.Combine(_root, "secret.json"), """{ "Greeting": { "Hello": "LEAK" } }""");

        _service = new LocalizationService(Options.Create(new LocalizationOptions { LanguageFilesPath = lang, DefaultLanguage = "en" }));
    }

    [Fact]
    public void Translates_and_formats()
        => Assert.Equal("Merhaba Ali", _service.Translate("Greeting.Hello", "tr", "Ali"));

    [Theory]
    [InlineData("../secret")]
    [InlineData("..\\secret")]
    [InlineData("C:/Windows/win")]
    public void Path_like_languages_never_read_files(string language)
    {
        Assert.False(_service.IsSupported(language));
        Assert.Equal("Hello x", _service.Translate("Greeting.Hello", language, "x"));
    }

    [Fact]
    public void Unsupported_locale_falls_back_to_default()
    {
        _service.SetLocale("xx");
        Assert.Equal("en", _service.CurrentLocale);
    }

    [Fact]
    public void Non_string_values_and_broken_placeholders_do_not_throw()
    {
        Assert.Equal("3", _service.Translate("Count"));
        Assert.Equal("Hello {0}", _service.Translate("Greeting.Hello", "en", Array.Empty<object>()));
    }

    [Fact]
    public void Accept_language_is_ordered_by_quality()
        => Assert.Equal(["de-de", "de", "tr", "en"],
            RequestLocalizationMiddleware.Candidates("en;q=0.5, tr;q=0.8, de-DE").Select(c => c.ToLowerInvariant()));

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
