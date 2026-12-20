using System.Text.Json;
using IronNet.Core.Exceptions;
using IronNet.Middleware;
using IronNet.Middleware.Common;
using IronNet.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class ExceptionHandlingTests
{
    private static async Task<JsonElement> Answer(Exception exception, TestLocalization localization)
    {
        var middleware = new ExceptionHandlingMiddleware(_ => throw exception, Options.Create(new ExceptionHandlingOptions()),
            NullLogger<ExceptionHandlingMiddleware>.Instance, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        await middleware.InvokeAsync(context, localization);
        Assert.Equal(400, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body).RootElement.Clone();
    }

    private static string Text(JsonElement body, string name)
        => body.EnumerateObject().First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Value.ToString();

    [Fact]
    public async Task A_bad_filter_answers_in_the_request_language_and_keeps_the_detail()
    {
        var localization = new TestLocalization();
        localization.Add("Exceptions.Filter.Invalid", "Filtre ya da sıralama geçersiz.");

        var body = await Answer(new InvalidFilterException("Filtering on 'password' is not allowed at position 0."), localization);

        Assert.Equal("Filtre ya da sıralama geçersiz.", Text(body, "message"));
        Assert.Contains("position 0", Text(body, "errors"));
    }

    [Fact]
    public async Task Without_the_key_the_message_is_english()
    {
        var body = await Answer(new InvalidFilterException("Unexpected character ';' at position 9."), new TestLocalization());
        Assert.Equal("The filter or sort is not valid.", Text(body, "message"));
    }
}
