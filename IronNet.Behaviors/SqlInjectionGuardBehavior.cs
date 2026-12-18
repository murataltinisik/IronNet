using System.Text.RegularExpressions;
using IronNet.Behaviors.Internal;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Rejects requests carrying a high-confidence SQL injection payload.
/// <para>
/// EF Core parameterizes every query, so this is defense in depth for code
/// paths that build SQL by hand. Earlier versions silently deleted ";", "--"
/// and words such as SELECT/UPDATE/TABLE from every string, which corrupted
/// ordinary text ("Table for two; window seat"), URLs and passwords. Now
/// nothing is rewritten: only unmistakable attack shapes are detected
/// (tautologies after a quote, UNION SELECT, stacked destructive statements,
/// comment injection after a quote, xp_cmdshell, time-based probes) and the
/// whole request is refused with 400.
/// </para>
/// <para>
/// Fields that legitimately contain SQL (a query editor, a tutorial) are
/// marked [NoSanitize].
/// </para>
/// </summary>
public partial class SqlInjectionGuardBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    private readonly ILocalizationService? _localizationService;

    public SqlInjectionGuardBehavior() { }

    public SqlInjectionGuardBehavior(ILocalizationService localizationService)
        => _localizationService = localizationService;

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        RequestWalker.Walk(request, (path, value, _) =>
        {
            if (IsSuspicious(value))
            {
                string message = _localizationService?.Translate("Exceptions.Request.SuspiciousInput", path)
                                 ?? "The request contains input that is not allowed.";
                throw new SuspiciousInputException(message, path);
            }

            return value;
        });

        return await next(cancellationToken);
    }

    internal static bool IsSuspicious(string value)
        => value.Length >= 6 && SqlAttack().IsMatch(value);

    [GeneratedRegex("""
        '\s*(or|and)\s+('?\w+'?)\s*(=|<>|!=|like)\s*('?\w+'?)      # ' OR 1=1  /  ' or 'a'='a
        | '\s*(or|and)\s+(true|false)\b                             # ' OR true
        | \bunion(\s+all)?\s+select\b                               # UNION SELECT
        | ;\s*(drop|truncate|alter)\s+(table|database|schema|user|login|view|procedure)\b   # stacked statements,
        | ;\s*delete\s+from\b | ;\s*insert\s+into\b                 # written precisely enough that ordinary
        | ;\s*update\s+\S+\s+set\b | ;\s*(exec|execute)\s+\w | ;\s*shutdown\b   # prose ("done; update docs") passes
        | '\s*(--|\#|/\*)                                           # quote followed by a comment
        | \bxp_cmdshell\b | \bsp_executesql\b
        | \b(waitfor\s+delay|pg_sleep\s*\(|sleep\s*\(\s*\d+\s*\)|benchmark\s*\()
        | \binformation_schema\.\w+
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex SqlAttack();
}
