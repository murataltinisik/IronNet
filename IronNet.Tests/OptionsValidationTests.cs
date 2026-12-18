using IronNet.Jwt;
using IronNet.Mail.Smtp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class OptionsValidationTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Fact]
    public async Task Host_start_lists_every_problem_with_its_configuration_path()
    {
        var builder = Host.CreateApplicationBuilder();
        IConfiguration configuration = Config(
            ("IronNet:Services:Jwt:Secret", "short"),
            ("IronNet:Services:Jwt:Issuer", "api"),
            ("IronNet:Services:Mail:Port", "70000"));
        builder.Services.AddIronNetJwt(configuration);
        builder.Services.AddIronNetSmtpMail(configuration);

        using IHost host = builder.Build();
        // One OptionsValidationException per options type, together in an AggregateException.
        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync());
        var failures = (error is AggregateException many ? many.InnerExceptions : [error]).Cast<OptionsValidationException>();

        string all = string.Join("\n", failures.SelectMany(f => f.Failures));
        Assert.Contains("IronNet:Services:Jwt:Secret: must be at least 32 bytes", all);
        Assert.Contains("IronNet:Services:Jwt:Audience: is required.", all);
        Assert.DoesNotContain("Jwt:Issuer", all);
        Assert.Contains("IronNet:Services:Mail:Host: is required.", all);
        Assert.Contains("IronNet:Services:Mail:Port: must be between 1 and 65535", all);
    }

    [Fact]
    public void Valid_options_pass()
    {
        var services = new ServiceCollection();
        services.AddIronNetJwt(Config(
            ("IronNet:Services:Jwt:Secret", new string('s', 40)),
            ("IronNet:Services:Jwt:Issuer", "api"),
            ("IronNet:Services:Jwt:Audience", "app")));

        using var provider = services.BuildServiceProvider();
        Assert.Equal("api", provider.GetRequiredService<IOptions<JwtOptions>>().Value.Issuer);
    }
}
