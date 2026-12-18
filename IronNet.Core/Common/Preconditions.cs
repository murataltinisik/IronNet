using IronNet.Core.Exceptions;

namespace IronNet.Core.Common;

/// <summary>
/// The request's If-Match precondition (IronNet.Web reads it from the HTTP
/// request). Call <see cref="Check"/> in an update or delete handler after
/// loading the entity: the change goes ahead only if the client edited the
/// version it is changing, otherwise 412 Precondition Failed.
/// </summary>
public interface IRequestPreconditions
{
    /// <summary>The raw If-Match header, null when the request has none.</summary>
    string? IfMatch { get; }

    /// <summary>
    /// Throws <see cref="PreconditionFailedException"/> when If-Match names
    /// another version of <paramref name="entity"/>, and
    /// <see cref="PreconditionRequiredException"/> when If-Match is required
    /// but missing. Entities without <see cref="IConcurrencyAware"/> and calls
    /// outside an HTTP request pass.
    /// </summary>
    void Check(object entity);
}

/// <summary>ETag values for IronNet resources.</summary>
public static class ETags
{
    /// <summary>The strong ETag of an <see cref="IConcurrencyAware"/> entity: its stamp.</summary>
    public static string For(Guid concurrencyStamp) => $"\"{concurrencyStamp:N}\"";

    /// <summary>The entity tags of an If-Match / If-None-Match header ("*" stays "*").</summary>
    public static IEnumerable<string> Parse(string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) yield break;
        var i = 0;
        while (i < header.Length)
        {
            while (i < header.Length && (header[i] == ',' || char.IsWhiteSpace(header[i]))) i++;
            if (i >= header.Length) yield break;
            if (header[i] == '*') { yield return "*"; i++; continue; }
            var start = i;
            if (string.CompareOrdinal(header, i, "W/", 0, 2) == 0) i += 2;
            if (i < header.Length && header[i] == '"')
            {
                var end = header.IndexOf('"', i + 1);
                if (end < 0) yield break;
                yield return header[start..(end + 1)];
                i = end + 1;
            }
            else
            {
                // Not a quoted tag: skip to the next comma.
                var comma = header.IndexOf(',', i);
                i = comma < 0 ? header.Length : comma;
            }
        }
    }

    /// <summary>
    /// Strong comparison (If-Match): weak tags never match, as RFC 9110 says,
    /// because a weak tag does not promise the client saw these exact bytes.
    /// </summary>
    public static bool MatchesStrong(string? header, string etag)
        => !etag.StartsWith("W/", StringComparison.Ordinal)
           && Parse(header).Any(t => t == "*" || t == etag);

    /// <summary>Weak comparison (If-None-Match): W/ prefixes are ignored.</summary>
    public static bool MatchesWeak(string? header, string etag)
    {
        var opaque = Opaque(etag);
        return Parse(header).Any(t => t == "*" || Opaque(t) == opaque);
    }

    private static string Opaque(string tag) => tag.StartsWith("W/", StringComparison.Ordinal) ? tag[2..] : tag;
}
