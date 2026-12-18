using Asp.Versioning;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Testing;
using IronNet.Versioning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace IronNet.Tests.Versioning;

[ApiController, ApiVersion("0.9"), Route("api/v{version:apiVersion}/items")]
public class ItemsV09Controller : ControllerBase
{
    [HttpGet] public string Get() => "v0.9";
}

[ApiController, ApiVersion("1.0"), Route("api/v{version:apiVersion}/items")]
public class ItemsV1Controller : ControllerBase
{
    [HttpGet] public string Get() => "v1";
}

[ApiController, ApiVersion("2.0"), Route("api/v{version:apiVersion}/items")]
public class ItemsV2Controller : ControllerBase
{
    [HttpGet] public string Get() => "v2";
}

[ApiController, ApiVersion("1.0"), ApiVersion("2.0"), Route("api/things")]
public class ThingsController : ControllerBase
{
    [HttpGet] public string Get() => "things " + HttpContext.RequestedApiVersion;
}

public class ApiVersioningTests : IAsyncLifetime
{
    private static readonly Type[] Controllers = [typeof(ItemsV09Controller), typeof(ItemsV1Controller), typeof(ItemsV2Controller), typeof(ThingsController)];

    private sealed class OnlyThese : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            foreach (var t in Controllers) feature.Controllers.Add(System.Reflection.IntrospectionExtensions.GetTypeInfo(t));
        }
    }

    private IHost _host = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var settings = new ApiVersioningSettings
        {
            Versions =
            [
                new() { Version = "0.9", DeprecatedAt = DateTimeOffset.UtcNow.AddDays(-60), SunsetAt = DateTimeOffset.UtcNow.AddDays(-1) },
                new() { Version = "1.0", DeprecatedAt = DateTimeOffset.UtcNow.AddDays(-1), SunsetAt = DateTimeOffset.UtcNow.AddDays(90), Link = "https://example.test/migrate-to-v2" }
            ]
        };
        _host = await new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services =>
            {
                services.AddSingleton<ILocalizationService, TestLocalization>();
                services.AddControllers().ConfigureApplicationPartManager(m => m.FeatureProviders.Add(new OnlyThese()));
                services.AddIronNetApiVersioning(settings);
            })
            .Configure(app =>
            {
                app.Use(async (context, next) =>
                {
                    try { await next(context); }
                    catch (SafeException ex) { context.Response.StatusCode = ex.StatusCode; await context.Response.WriteAsync(ex.Message); }
                });
                app.UseRouting();
                app.UseIronNetApiVersioning();
                app.UseEndpoints(e => e.MapControllers());
            })).StartAsync();
        _client = _host.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _host.StopAsync();
        _host.Dispose();
    }

    [Fact]
    public async Task The_url_segment_selects_the_controller()
    {
        Assert.Equal("v1", await _client.GetStringAsync("/api/v1/items"));
        Assert.Equal("v2", await _client.GetStringAsync("/api/v2.0/items"));
        var unknown = await _client.GetAsync("/api/v7/items");
        Assert.False(unknown.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Header_query_and_default_versions()
    {
        Assert.Equal("things 1.0", await _client.GetStringAsync("/api/things"));
        Assert.Equal("things 2.0", await _client.GetStringAsync("/api/things?api-version=2.0"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/things");
        request.Headers.Add("X-Api-Version", "2");
        var response = await _client.SendAsync(request);
        Assert.Equal("things 2", await response.Content.ReadAsStringAsync()); // the version as the client wrote it
        Assert.Contains("2.0", string.Join(",", response.Headers.GetValues("api-supported-versions")));
    }

    [Fact]
    public async Task Deprecated_versions_announce_their_sunset()
    {
        var response = await _client.GetAsync("/api/v1/items");
        Assert.True(response.IsSuccessStatusCode);
        Assert.True(response.Headers.Contains("Deprecation"));
        Assert.True(response.Headers.Contains("Sunset"));
        Assert.Contains("migrate-to-v2", string.Join(",", response.Headers.GetValues("Link")));

        var current = await _client.GetAsync("/api/v2/items");
        Assert.False(current.Headers.Contains("Deprecation"));
        Assert.False(current.Headers.Contains("Sunset"));
    }

    [Fact]
    public async Task Retired_versions_are_gone()
    {
        var response = await _client.GetAsync("/api/v0.9/items");
        Assert.Equal(410, (int)response.StatusCode);
        Assert.Equal("Exceptions.Api.VersionRetired", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Settings_are_validated()
    {
        var errors = new ApiVersioningSettings
        {
            DefaultVersion = "x.y",
            Versions =
            [
                new() { Version = "1.0", DeprecatedAt = DateTimeOffset.UtcNow, SunsetAt = DateTimeOffset.UtcNow.AddDays(-1), Link = "relative" },
                new() { Version = "1.0", SunsetAt = DateTimeOffset.UtcNow },
                new() { Version = "2.0" }
            ]
        }.Validate().ToList();
        Assert.Contains(errors, e => e.StartsWith("DefaultVersion"));
        Assert.Contains(errors, e => e.Contains("SunsetAt is before"));
        Assert.Contains(errors, e => e.Contains("absolute URL"));
        Assert.Contains(errors, e => e.Contains("listed twice"));
        Assert.Contains(errors, e => e.Contains("Versions[2.0]"));
        Assert.Empty(new ApiVersioningSettings().Validate());
    }
}
