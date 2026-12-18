using System.Collections.Concurrent;
using System.Net;
using Ganss.Xss;
using IronNet.Behaviors.Internal;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Removes HTML/script from every string on an incoming request (nested
/// objects and collections included) before the handler sees it.
/// <para>
/// Plain-text fields (no [AllowedHtml]) come out as plain text, not HTML:
/// tags are stripped and the sanitizer's entity encoding is undone, so
/// "Tom &amp; Jerry" or "a &lt; b" are stored exactly as typed instead of
/// "Tom &amp;amp; Jerry". This is repeated until the value is stable, so
/// encoded payloads ("&amp;lt;script&amp;gt;") cannot turn into tags.
/// Rendering code must still encode text (React and Razor do).
/// </para>
/// <para>
/// Fields with [AllowedHtml("b", "i", "a")] keep those tags and stay HTML.
/// [NoSanitize] and [SensitiveData] properties are left untouched.
/// </para>
/// </summary>
public class XssSanitizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private const int MaxPasses = 4;

    // Sanitizers are thread-safe once configured; build one per tag set.
    private static readonly ConcurrentDictionary<string, HtmlSanitizer> Sanitizers = new();

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        RequestWalker.Walk(request, (_, value, tags) => Sanitize(value, tags));
        return await next(cancellationToken);
    }

    internal static string Sanitize(string value, string[]? allowedTags)
    {
        // Nothing that could form a tag or entity: leave it alone (the common case).
        if (value.IndexOfAny(['<', '&']) < 0) return value;

        var sanitizer = SanitizerFor(allowedTags);

        if (allowedTags is { Length: > 0 })
            return sanitizer.Sanitize(value);

        string current = value;
        for (int pass = 0; pass < MaxPasses; pass++)
        {
            string next = WebUtility.HtmlDecode(sanitizer.Sanitize(current));
            if (next == current) return next;
            current = next;
        }

        return current;
    }

    private static HtmlSanitizer SanitizerFor(string[]? allowedTags)
    {
        string key = allowedTags is null ? string.Empty : string.Join(',', allowedTags.Order());

        return Sanitizers.GetOrAdd(key, _ =>
        {
            var sanitizer = new HtmlSanitizer();
            sanitizer.AllowedTags.Clear();

            foreach (var tag in allowedTags ?? [])
                sanitizer.AllowedTags.Add(tag);

            return sanitizer;
        });
    }
}
