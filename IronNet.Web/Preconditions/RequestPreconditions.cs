using IronNet.Core.Common;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IronNet.Web.Preconditions;

/// <summary>Bound from "IronNet:Services:Preconditions".</summary>
public class PreconditionOptions : IValidatedOptions
{
    /// <summary>
    /// PUT, PATCH and DELETE of an <see cref="IConcurrencyAware"/> entity must
    /// send If-Match (428 otherwise). Off by default so existing clients keep working.
    /// </summary>
    public bool RequireIfMatch { get; set; }

    public IEnumerable<string> Validate() => [];
}

public sealed class RequestPreconditions(IHttpContextAccessor accessor, ILocalizationService localization, IOptions<PreconditionOptions> options)
    : IRequestPreconditions
{
    public string? IfMatch
    {
        get
        {
            var value = accessor.HttpContext?.Request.Headers.IfMatch.ToString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }

    public void Check(object entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity is not IConcurrencyAware versioned || accessor.HttpContext is not { } context) return;

        var header = IfMatch;
        if (header is null)
        {
            var method = context.Request.Method;
            if (options.Value.RequireIfMatch && (HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method)))
                throw new PreconditionRequiredException(localization.Translate("Exceptions.Precondition.Required"));
            return;
        }

        if (!ETags.MatchesStrong(header, ETags.For(versioned.ConcurrencyStamp)))
            throw new PreconditionFailedException(localization.Translate("Exceptions.Precondition.Failed"));
    }
}
