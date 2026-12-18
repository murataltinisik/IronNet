using System.Globalization;
using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;

namespace IronNet.Middleware;

/// <summary>
/// Picks the response language from Accept-Language. Languages are tried in
/// the client's preference order (q-values), each first as sent ("pt-BR")
/// and then by its primary tag ("pt"); the first one with a translation file
/// wins. Nothing supported → the default language.
/// </summary>
public class RequestLocalizationMiddleware
{
    // Bounds the work a hostile header can cause.
    private const int MaxHeaderLength = 256;
    private const int MaxCandidates = 10;

    private readonly RequestDelegate _next;

    public RequestLocalizationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ILocalizationService localizationService)
    {
        string? acceptLanguage = context.Request.Headers.AcceptLanguage.FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(acceptLanguage) && acceptLanguage.Length <= MaxHeaderLength)
        {
            foreach (string candidate in Candidates(acceptLanguage))
            {
                if (!localizationService.IsSupported(candidate)) continue;

                localizationService.SetLocale(candidate);
                break;
            }
        }

        await _next(context);
    }

    /// <summary>"tr-TR,tr;q=0.9,en;q=0.8" → tr-tr, tr, en (by descending q).</summary>
    internal static IEnumerable<string> Candidates(string header)
    {
        var entries = header
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(MaxCandidates)
            .Select((part, index) =>
            {
                string[] pieces = part.Split(';', StringSplitOptions.TrimEntries);
                double quality = 1;

                foreach (string piece in pieces.Skip(1))
                {
                    if (piece.StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                        && double.TryParse(piece[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out double q))
                        quality = q;
                }

                return (Tag: pieces[0], Quality: quality, Index: index);
            })
            .Where(e => e.Quality > 0 && e.Tag != "*")
            .OrderByDescending(e => e.Quality)
            .ThenBy(e => e.Index);

        foreach (var entry in entries)
        {
            yield return entry.Tag;

            int dash = entry.Tag.IndexOf('-');
            if (dash > 0) yield return entry.Tag[..dash];
        }
    }
}
