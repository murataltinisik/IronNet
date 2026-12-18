using System.Text.Json;
using IronNet.Core.Attributes;
using IronNet.OpenApi;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Reflection;
using Xunit;

namespace IronNet.Tests.Documenting;

[RequirePermission("Orders.Create", "Orders.Admin"), RateLimit(5, 60), Idempotent(30), AllowApiKey, RequireTwoFactor]
public sealed class CreateOrderCommand : IRequest<Guid>
{
    public string Product { get; set; } = "";
}

[AllowAnonymousRequest, Cacheable("orders", 15, PerUser = true), FeatureGate("NewCatalog")]
public sealed class ListOrdersQuery : IRequest<string[]>
{
    public int Page { get; set; }
}

[RequireRole("SUPER_ADMIN")]
public sealed class PurgeOrdersCommand : IRequest;

[ApiController, Route("api/orders")]
public class OrdersController : ControllerBase
{
    /// <summary>Creates an order.</summary>
    [HttpPost]
    public IActionResult Create([FromBody] CreateOrderCommand command) => Ok(command.Product);

    [HttpGet("page/{page}")]
    public async Task<IActionResult> List([FromRoute] int page)
        => Ok(await Task.FromResult(new ListOrdersQuery { Page = page }));

    [HttpDelete]
    [HandlesRequest(typeof(PurgeOrdersCommand))]
    public IActionResult Purge() => NoContent();

    [HttpGet("health")]
    public IActionResult Health() => Ok();
}

public class OpenApiTests
{
    private sealed class OnlyOrders : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(typeof(OrdersController).GetTypeInfo());
        }
    }

    private static async Task<JsonElement> Document()
    {
        using var host = await new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services =>
            {
                services.AddControllers().ConfigureApplicationPartManager(m => m.FeatureProviders.Add(new OnlyOrders()));
                services.AddOpenApi(o => o.AddIronNet(x => x.ApiKeyHeader = "X-Key"));
            })
            .Configure(app =>
            {
                app.UseRouting();
                app.UseEndpoints(e => { e.MapControllers(); e.MapOpenApi(); });
            })).StartAsync();
        var json = await host.GetTestClient().GetStringAsync("/openapi/v1.json");
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public async Task Requirements_of_the_sent_requests_appear_in_the_document()
    {
        var doc = await Document();
        var paths = doc.GetProperty("paths");

        var create = paths.GetProperty("/api/orders").GetProperty("post");
        var ext = create.GetProperty("x-ironnet");
        Assert.Equal(["Orders.Create", "Orders.Admin"], ext.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(5, ext.GetProperty("rateLimit").GetProperty("requests").GetInt32());
        Assert.True(ext.GetProperty("twoFactor").GetBoolean());
        Assert.Equal(30, ext.GetProperty("idempotent").GetProperty("minutes").GetInt32());
        var responses = create.GetProperty("responses");
        foreach (var code in new[] { "401", "403", "409", "429" }) Assert.True(responses.TryGetProperty(code, out _), code);
        var security = create.GetProperty("security").EnumerateArray().Select(s => s.EnumerateObject().Single().Name).ToList();
        Assert.Equal(["Bearer", "ApiKey"], security);
        var description = create.GetProperty("description").GetString()!;
        Assert.Contains("`Orders.Create`", description);
        Assert.Contains("`X-Key`", description);

        var list = paths.GetProperty("/api/orders/page/{page}").GetProperty("get");
        Assert.True(list.GetProperty("x-ironnet").GetProperty("anonymous").GetBoolean());
        Assert.Equal("ListOrdersQuery", list.GetProperty("x-ironnet").GetProperty("requests")[0].GetString());
        Assert.False(list.TryGetProperty("security", out _));
        Assert.False(list.GetProperty("responses").TryGetProperty("401", out _));
        Assert.Contains("Cached for 15 min per user", list.GetProperty("description").GetString());
        Assert.Equal("NewCatalog", list.GetProperty("x-ironnet").GetProperty("features")[0].GetString());

        var purge = paths.GetProperty("/api/orders").GetProperty("delete");
        Assert.Equal("SUPER_ADMIN", purge.GetProperty("x-ironnet").GetProperty("roles")[0].GetString());

        Assert.False(paths.GetProperty("/api/orders/health").GetProperty("get").TryGetProperty("x-ironnet", out _));

        var schemes = doc.GetProperty("components").GetProperty("securitySchemes");
        Assert.Equal("bearer", schemes.GetProperty("Bearer").GetProperty("scheme").GetString());
        Assert.Equal("X-Key", schemes.GetProperty("ApiKey").GetProperty("name").GetString());
    }

    [Fact]
    public void Requests_are_found_in_parameters_bodies_and_attributes()
    {
        Assert.Equal([typeof(CreateOrderCommand)], RequestTypes.Of(typeof(OrdersController).GetMethod(nameof(OrdersController.Create))!));
        Assert.Equal([typeof(ListOrdersQuery)], RequestTypes.Of(typeof(OrdersController).GetMethod(nameof(OrdersController.List))!));
        Assert.Equal([typeof(PurgeOrdersCommand)], RequestTypes.Of(typeof(OrdersController).GetMethod(nameof(OrdersController.Purge))!));
        Assert.Empty(RequestTypes.Of(typeof(OrdersController).GetMethod(nameof(OrdersController.Health))!));
    }
}
