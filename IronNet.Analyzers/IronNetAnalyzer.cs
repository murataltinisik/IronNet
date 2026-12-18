using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace IronNet.Analyzers;

/// <summary>
/// Finds IronNet attribute mistakes that compile fine but fail, or silently do
/// nothing, at run time: cache key placeholders that match no property, cache
/// removals that match no cached key, attributes whose interface is missing,
/// contradictory authorization attributes, and pipeline behaviors MediatR
/// skips for value-type or void requests.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class IronNetAnalyzer : DiagnosticAnalyzer
{
    private const string Category = "IronNet";
    private const string Attributes = "IronNet.Core.Attributes.";

    internal static readonly DiagnosticDescriptor UnknownPlaceholder = new(
        "IRN001", "Cache key placeholder matches no property",
        "'{{{0}}}' in the cache key of {1} is not a public property of the request; the key would contain the literal text",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
        description: "KeyTemplate fills {Name} placeholders from the request's public properties. An unknown name stays in the key as written, so every request shares one cache entry or the removal never matches.");

    internal static readonly DiagnosticDescriptor UnmatchedRemoval = new(
        "IRN002", "Cache removal matches no cached key",
        "[CacheRemove(\"{0}\")] on {1} matches no [Cacheable] key in this project",
        Category, DiagnosticSeverity.Info, isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd,
        description: "Usually a typo between [Cacheable] and [CacheRemove]. Ignore it when the key is cached elsewhere (another project or ICacheService directly).");

    internal static readonly DiagnosticDescriptor IdempotentWithoutKey = new(
        "IRN003", "[Idempotent] request without an idempotency key",
        "{0} has [Idempotent] but does not implement IIdempotentRequest, so IdempotencyBehavior never applies",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor RecaptchaWithoutToken = new(
        "IRN004", "[RequireRecaptcha] request without a token",
        "{0} has [RequireRecaptcha] but does not implement IRecaptchaRequest; every call fails at run time",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor AnonymousWithRequirements = new(
        "IRN005", "[AllowAnonymousRequest] overrides access requirements",
        "{0} has [AllowAnonymousRequest] and [{1}]; anonymous access wins and [{1}] is never checked",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor SkippedBehavior = new(
        "IRN006", "Pipeline behavior is skipped for some requests",
        "MediatR skips {0} for requests that {1}; use 'where TRequest : notnull' and no constraint on TResponse",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
        description: "MediatR leaves out an open behavior whose generic constraints do not fit the request. 'where TResponse : class' excludes bool/int/Guid responses and 'where TRequest : IRequest<TResponse>' excludes commands without a response, so security behaviors silently stop running for them.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
        UnknownPlaceholder, UnmatchedRemoval, IdempotentWithoutKey, RecaptchaWithoutToken, AnonymousWithRequirements, SkippedBehavior);

    private static readonly Regex Placeholder = new(@"\{(\w+)\}", RegexOptions.Compiled);

    private static readonly string[] AccessAttributes =
    [
        "RequireRoleAttribute", "RequirePermissionAttribute", "RequireTwoFactorAttribute"
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            // Projects that do not reference IronNet.Core pay nothing.
            if (start.Compilation.GetTypeByMetadataName(Attributes + "CacheableAttribute") is null) return;

            var cached = new ConcurrentBag<string>();
            var removals = new ConcurrentBag<(string Key, bool IsPrefix, string Type, Location Location)>();

            start.RegisterSymbolAction(symbol => AnalyzeType(symbol, cached, removals), SymbolKind.NamedType);
            start.RegisterCompilationEndAction(end =>
            {
                string[] keys = cached.Distinct().ToArray();
                foreach (var removal in removals)
                {
                    bool matches = keys.Any(key => removal.IsPrefix
                        ? CanStartWith(key, removal.Key)
                        : ToPattern(key).IsMatch(Literal(removal.Key)));
                    if (!matches)
                        end.ReportDiagnostic(Diagnostic.Create(UnmatchedRemoval, removal.Location, removal.Key, removal.Type));
                }
            });
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, ConcurrentBag<string> cached,
        ConcurrentBag<(string, bool, string, Location)> removals)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)) return;

        CheckBehavior(context, type);

        ImmutableArray<AttributeData> attributes = AllAttributes(type);
        if (attributes.Length == 0) return;

        HashSet<string> properties = PublicProperties(type);
        string name = type.Name;

        foreach (AttributeData attribute in attributes)
        {
            string? attributeName = IronNetAttribute(attribute);
            if (attributeName is not ("CacheableAttribute" or "CacheRemoveAttribute")) continue;
            if (attribute.ConstructorArguments.Length == 0 || attribute.ConstructorArguments[0].Value is not string key) continue;

            Location location = LocationOf(attribute, type);

            foreach (Match match in Placeholder.Matches(key))
            {
                string placeholder = match.Groups[1].Value;
                if (!properties.Contains(placeholder))
                    context.ReportDiagnostic(Diagnostic.Create(UnknownPlaceholder, location, placeholder, name));
            }

            if (attributeName == "CacheableAttribute")
            {
                cached.Add(key);
            }
            else
            {
                bool isPrefix = attribute.NamedArguments.Any(a => a.Key == "IsPrefix" && a.Value.Value is true)
                                || attribute.ConstructorArguments.Length > 1 && attribute.ConstructorArguments[1].Value is true;
                removals.Add((key, isPrefix, name, location));
            }
        }

        bool Has(string attributeName) => attributes.Any(a => IronNetAttribute(a) == attributeName);

        if (Has("IdempotentAttribute") && !Implements(type, "IronNet.Core.Interfaces.IIdempotentRequest"))
            context.ReportDiagnostic(Diagnostic.Create(IdempotentWithoutKey, LocationOf(attributes.First(a => IronNetAttribute(a) == "IdempotentAttribute"), type), name));

        if (Has("RequireRecaptchaAttribute") && !Implements(type, "IronNet.Core.Recaptcha.IRecaptchaRequest"))
            context.ReportDiagnostic(Diagnostic.Create(RecaptchaWithoutToken, LocationOf(attributes.First(a => IronNetAttribute(a) == "RequireRecaptchaAttribute"), type), name));

        if (Has("AllowAnonymousRequestAttribute"))
        {
            foreach (string access in AccessAttributes.Where(Has))
            {
                AttributeData anonymous = attributes.First(a => IronNetAttribute(a) == "AllowAnonymousRequestAttribute");
                context.ReportDiagnostic(Diagnostic.Create(AnonymousWithRequirements, LocationOf(anonymous, type), name,
                    access.Substring(0, access.Length - "Attribute".Length)));
            }
        }
    }

    /// <summary>IRN006: an open IPipelineBehavior whose constraints keep it away from some requests.</summary>
    private static void CheckBehavior(SymbolAnalysisContext context, INamedTypeSymbol type)
    {
        if (!type.IsGenericType || type.IsAbstract) return;

        INamedTypeSymbol? behavior = type.AllInterfaces.FirstOrDefault(i =>
            i.OriginalDefinition.ToDisplayString() == "MediatR.IPipelineBehavior<TRequest, TResponse>");
        if (behavior is null) return;
        if (behavior.TypeArguments[0] is not ITypeParameterSymbol request || behavior.TypeArguments[1] is not ITypeParameterSymbol response) return;
        // Only open behaviors registered for every request; a closed one is meant for its own request.
        if (!SymbolEqualityComparer.Default.Equals(request.DeclaringType, type)) return;

        var reasons = new List<string>();
        if (response.HasReferenceTypeConstraint || response.HasValueTypeConstraint || response.ConstraintTypes.Length > 0)
            reasons.Add("return a value type (bool, int, Guid)");
        if (request.ConstraintTypes.Any(c => c.OriginalDefinition.ToDisplayString() == "MediatR.IRequest<TResponse>"))
            reasons.Add("return nothing (IRequest)");
        if (reasons.Count == 0) return;

        Location location = type.Locations.FirstOrDefault() ?? Location.None;
        context.ReportDiagnostic(Diagnostic.Create(SkippedBehavior, location, type.Name, string.Join(" or ", reasons)));
    }

    private static ImmutableArray<AttributeData> AllAttributes(INamedTypeSymbol type)
        => type.GetAttributes().Where(a => IronNetAttribute(a) is not null).ToImmutableArray();

    private static string? IronNetAttribute(AttributeData attribute)
    {
        INamedTypeSymbol? @class = attribute.AttributeClass;
        if (@class is null) return null;
        string full = @class.ToDisplayString();
        return full.StartsWith(Attributes) ? @class.Name : null;
    }

    /// <summary>The names KeyTemplate can resolve: public properties with a getter, own or inherited.</summary>
    private static HashSet<string> PublicProperties(INamedTypeSymbol type)
    {
        var names = new HashSet<string>(System.StringComparer.Ordinal);
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (IPropertySymbol property in current.GetMembers().OfType<IPropertySymbol>())
            {
                if (property.DeclaredAccessibility == Accessibility.Public && property.GetMethod is not null && !property.IsIndexer)
                    names.Add(property.Name);
            }
        }
        return names;
    }

    private static bool Implements(INamedTypeSymbol type, string interfaceName)
        => type.AllInterfaces.Any(i => i.ToDisplayString() == interfaceName);

    private static Location LocationOf(AttributeData attribute, INamedTypeSymbol type)
        => attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? type.Locations.FirstOrDefault() ?? Location.None;

    /// <summary>"Products:{Id}" → ^Products:.*$, placeholders standing for any value.</summary>
    internal static Regex ToPattern(string key)
    {
        string pattern = string.Join(".*", Placeholder.Split(key).Select((part, index) => index % 2 == 1 ? null : Regex.Escape(part)).Where(p => p is not null));
        return new Regex("^" + pattern + "$", RegexOptions.Singleline);
    }

    /// <summary>A removal key compared as text: its own placeholders become a value that ".*" accepts.</summary>
    private static string Literal(string key) => Placeholder.Replace(key, "x");

    /// <summary>
    /// Whether some key the cached template produces starts with the prefix:
    /// the prefix must match the template up to any point, placeholders
    /// standing for any text.
    /// </summary>
    internal static bool CanStartWith(string cachedKey, string prefix)
    {
        string[] literals = Placeholder.Split(cachedKey).Where((_, index) => index % 2 == 0).ToArray();
        var alternatives = new List<string>();
        for (int i = 0; i < literals.Length; i++)
        {
            string head = string.Concat(literals.Take(i).Select(l => Regex.Escape(l) + ".*"));
            for (int length = 0; length <= literals[i].Length; length++)
                alternatives.Add(head + Regex.Escape(literals[i].Substring(0, length)));
        }
        return Regex.IsMatch(Literal(prefix), "^(?:" + string.Join("|", alternatives) + ")$", RegexOptions.Singleline);
    }
}
