using System.Text;
using IronNet.Core.Attributes;
using IronNet.Core.Common;
using IronNet.Core.Exceptions;
using IronNet.Middleware;
using IronNet.Testing;
using IronNet.Web.Preconditions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

public class ETagTests
{
    private sealed class Versioned : IConcurrencyAware
    {
        public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
    }

    private static async Task<(HttpContext Context, string Body)> Run(string method, string json, int status = 200,
        string? ifNoneMatch = null, string contentType = "application/json; charset=utf-8", bool noETag = false, int max = 1024 * 1024)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        if (ifNoneMatch is not null) context.Request.Headers.IfNoneMatch = ifNoneMatch;
        if (noETag) context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new NoETagAttribute()), "x"));
        var output = new MemoryStream();
        context.Response.Body = output;
        var middleware = new ETagMiddleware(async c =>
        {
            c.Response.StatusCode = status;
            c.Response.ContentType = contentType;
            await c.Response.WriteAsync(json);
        }, Options.Create(new ETagOptions { MaxBodyBytes = max }));
        await middleware.InvokeAsync(context);
        return (context, Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public async Task Get_gets_a_weak_etag_and_304_when_unchanged()
    {
        var (first, body) = await Run("GET", """{"items":[1,2,3]}""");
        var etag = first.Response.Headers.ETag.ToString();
        Assert.StartsWith("W/\"", etag);
        Assert.Equal("""{"items":[1,2,3]}""", body);

        var (second, empty) = await Run("GET", """{"items":[1,2,3]}""", ifNoneMatch: etag);
        Assert.Equal(304, second.Response.StatusCode);
        Assert.Equal("", empty);

        var (changed, changedBody) = await Run("GET", """{"items":[1,2,4]}""", ifNoneMatch: etag);
        Assert.Equal(200, changed.Response.StatusCode);
        Assert.NotEqual(etag, changed.Response.Headers.ETag.ToString());
        Assert.Equal("""{"items":[1,2,4]}""", changedBody);
    }

    [Fact]
    public async Task A_concurrency_stamp_becomes_a_strong_etag_on_any_method()
    {
        var stamp = Guid.NewGuid();
        var (get, _) = await Run("GET", $$"""{"id":1,"nested":{"concurrencyStamp":"{{Guid.NewGuid()}}"},"concurrencyStamp":"{{stamp}}"}""");
        Assert.Equal(ETags.For(stamp), get.Response.Headers.ETag.ToString());

        var (put, body) = await Run("PUT", $$"""{"ConcurrencyStamp":"{{stamp}}"}""", status: 202, ifNoneMatch: ETags.For(stamp));
        Assert.Equal(202, put.Response.StatusCode);
        Assert.Equal(ETags.For(stamp), put.Response.Headers.ETag.ToString());
        Assert.NotEmpty(body);

        var (post, _) = await Run("POST", """{"id":1}""");
        Assert.Equal(0, post.Response.Headers.ETag.Count);
    }

    [Fact]
    public async Task Errors_non_json_large_and_opted_out_responses_are_left_alone()
    {
        Assert.Equal(0, (await Run("GET", """{"error":"x"}""", status: 400)).Context.Response.Headers.ETag.Count);
        Assert.Equal(0, (await Run("GET", "hello", contentType: "text/plain")).Context.Response.Headers.ETag.Count);
        Assert.Equal(0, (await Run("GET", """{"a":1}""", noETag: true)).Context.Response.Headers.ETag.Count);

        var big = "{\"a\":\"" + new string('x', 4000) + "\"}";
        var (large, body) = await Run("GET", big, max: 1024);
        Assert.Equal(0, large.Response.Headers.ETag.Count);
        Assert.Equal(big, body);

        Assert.True((await Run("GET", """{"a":1}""", contentType: "application/problem+json")).Context.Response.Headers.ETag.Count == 1);
    }

    [Fact]
    public void Header_parsing_and_comparison_follow_the_rfc()
    {
        Assert.Equal(["\"a\"", "W/\"b\"", "*"], ETags.Parse(" \"a\" , W/\"b\",*").ToArray());
        Assert.True(ETags.MatchesStrong("\"x\", \"a\"", "\"a\""));
        Assert.False(ETags.MatchesStrong("W/\"a\"", "\"a\""));
        Assert.False(ETags.MatchesStrong("\"a\"", "W/\"a\""));
        Assert.True(ETags.MatchesWeak("W/\"a\"", "\"a\""));
        Assert.True(ETags.MatchesStrong("*", "\"a\""));
    }

    private static RequestPreconditions Preconditions(string method, string? ifMatch, bool require = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        if (ifMatch is not null) context.Request.Headers.IfMatch = ifMatch;
        return new RequestPreconditions(new HttpContextAccessor { HttpContext = context }, new TestLocalization(),
            Options.Create(new PreconditionOptions { RequireIfMatch = require }));
    }

    [Fact]
    public void If_match_must_name_the_current_version()
    {
        var entity = new Versioned();
        Preconditions("PUT", ETags.For(entity.ConcurrencyStamp)).Check(entity);
        Preconditions("PUT", "*").Check(entity);
        Preconditions("PUT", null).Check(entity);
        Preconditions("PUT", "\"anything\"").Check(new object());

        var stale = ETags.For(Guid.NewGuid());
        Assert.Equal(412, Assert.Throws<PreconditionFailedException>(() => Preconditions("PUT", stale).Check(entity)).StatusCode);
        Assert.Throws<PreconditionFailedException>(() => Preconditions("DELETE", "W/" + ETags.For(entity.ConcurrencyStamp)).Check(entity));
    }

    [Fact]
    public void If_match_can_be_required_for_changes()
    {
        var entity = new Versioned();
        Assert.Equal(428, Assert.Throws<PreconditionRequiredException>(() => Preconditions("PATCH", null, require: true).Check(entity)).StatusCode);
        Preconditions("POST", null, require: true).Check(entity);
        new RequestPreconditions(new HttpContextAccessor(), new TestLocalization(), Options.Create(new PreconditionOptions { RequireIfMatch = true })).Check(entity);
    }
}
