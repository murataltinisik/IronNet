using System.Security.Cryptography;
using System.Text.Json;
using IronNet.Core.Attributes;
using IronNet.Core.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace IronNet.Middleware;

/// <summary>Bound from "IronNet:Services:ETag".</summary>
public class ETagOptions : Core.Options.IValidatedOptions
{
    /// <summary>Larger responses are streamed through without an ETag.</summary>
    public int MaxBodyBytes { get; set; } = 1024 * 1024;

    public IEnumerable<string> Validate() => new Core.Options.OptionErrors()
        .Between(MaxBodyBytes, 1024, 64 * 1024 * 1024, "MaxBodyBytes");
}

/// <summary>
/// Conditional GETs and versioned responses for JSON APIs.
/// <list type="bullet">
/// <item>A JSON object with a <c>concurrencyStamp</c> (an <see cref="IConcurrencyAware"/>
/// entity or a DTO carrying its stamp) gets the strong ETag of that stamp, on
/// any successful method: the client sends it back as If-Match with the update,
/// and <see cref="IRequestPreconditions.Check"/> refuses a stale one with 412.</item>
/// <item>Other successful GET JSON gets a weak ETag hashed from the body.</item>
/// <item>A GET whose If-None-Match names the current ETag gets 304 without a body,
/// so polling clients and caches download nothing when nothing changed.</item>
/// </list>
/// Place it after UseRouting so <see cref="NoETagAttribute"/> is seen.
/// </summary>
public sealed class ETagMiddleware(RequestDelegate next, IOptions<ETagOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<NoETagAttribute>() is not null || HttpMethods.IsOptions(context.Request.Method))
        {
            await next(context);
            return;
        }

        var original = context.Response.Body;
        await using var buffer = new LimitedBufferStream(original, options.Value.MaxBodyBytes);
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = original;
        }

        if (buffer.PassedThrough) return;
        var body = buffer.Buffered;
        var response = context.Response;
        var etag = response.Headers.ETag.Count == 0 && Success(response.StatusCode) && IsJson(response.ContentType)
            ? Compute(context.Request.Method, body.Span)
            : null;

        if (etag is not null)
        {
            response.Headers.ETag = etag;
            var method = context.Request.Method;
            if ((HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) && response.StatusCode == StatusCodes.Status200OK
                && ETags.MatchesWeak(context.Request.Headers.IfNoneMatch, etag))
            {
                response.StatusCode = StatusCodes.Status304NotModified;
                response.ContentLength = null;
                response.Headers.ContentType = default;
                return;
            }
        }

        if (body.Length > 0) await original.WriteAsync(body, context.RequestAborted);
    }

    private static bool Success(int status) => status is >= 200 and < 300 and not StatusCodes.Status204NoContent;

    private static bool IsJson(string? contentType)
        => contentType is not null && MediaTypeHeaderValue.TryParse(contentType, out var media)
           && media.MediaType.HasValue
           && (media.MediaType.Value!.EndsWith("/json", StringComparison.OrdinalIgnoreCase)
               || media.MediaType.Value.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    private static string? Compute(string method, ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty) return null;
        if (Stamp(body) is { } stamp) return ETags.For(stamp);
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) return null;
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(body, hash);
        return $"W/\"{Convert.ToBase64String(hash[..16]).TrimEnd('=').Replace('+', '-').Replace('/', '_')}\"";
    }

    // Reads only the top level of the object; nested stamps belong to other resources.
    private static Guid? Stamp(ReadOnlySpan<byte> body)
    {
        try
        {
            var reader = new Utf8JsonReader(body);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();
                if (string.Equals(name, nameof(IConcurrencyAware.ConcurrencyStamp), StringComparison.OrdinalIgnoreCase))
                    return reader.TokenType == JsonTokenType.String && reader.TryGetGuid(out var stamp) && stamp != Guid.Empty ? stamp : null;
                reader.Skip();
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    /// <summary>Buffers up to a limit, then writes everything to the real body and steps aside.</summary>
    private sealed class LimitedBufferStream(Stream inner, int limit) : Stream
    {
        private MemoryStream? _buffer = new();

        public bool PassedThrough => _buffer is null;
        public ReadOnlyMemory<byte> Buffered => _buffer is null ? default : _buffer.GetBuffer().AsMemory(0, (int)_buffer.Length);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
        {
            if (_buffer is not null && _buffer.Length + data.Length <= limit)
            {
                _buffer.Write(data.Span);
                return;
            }
            await SpillAsync(cancellationToken);
            await inner.WriteAsync(data, cancellationToken);
        }

        public override Task WriteAsync(byte[] data, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(data.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(byte[] data, int offset, int count) => WriteAsync(data, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        // Writers flush after every response (MVC, the PipeWriter over this stream), so a
        // flush is not a sign of streaming; streamed endpoints opt out with [NoETag].
        public override Task FlushAsync(CancellationToken cancellationToken)
            => _buffer is null ? inner.FlushAsync(cancellationToken) : Task.CompletedTask;

        public override void Flush() { }

        private async Task SpillAsync(CancellationToken cancellationToken)
        {
            if (_buffer is null) return;
            var pending = _buffer;
            _buffer = null;
            if (pending.Length > 0) await inner.WriteAsync(pending.GetBuffer().AsMemory(0, (int)pending.Length), cancellationToken);
            await pending.DisposeAsync();
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
