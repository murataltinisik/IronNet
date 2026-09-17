using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Scrubs common SQL injection patterns (keywords, comment sequences,
/// statement terminators) from every string property on an incoming
/// request. This is a defense-in-depth measure — parameterized queries
/// (via EF Core) already prevent SQL injection at the database layer,
/// so this behavior guards against SQL-like fragments reaching logs,
/// dynamic queries, or any code path that might not be parameterized.
/// Recurses into nested objects and collections, mirroring
/// XssSanitizationBehavior's traversal.
/// </summary>
public class SqlInjectionGuardBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    // Matches common SQL injection building blocks: statement keywords
    // followed by whitespace (to avoid false positives on ordinary words
    // like "selection" or "insertable"), comment sequences, and
    // statement/command separators.
    private static readonly Regex SqlPatternRegex = new(
        @"(\b(SELECT|INSERT|UPDATE|DELETE|DROP|ALTER|EXEC|EXECUTE|UNION|CREATE|TRUNCATE|TABLE)\s)|(--)|(;)|(/\*)|(\*/)|(\bXP_\w+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<Type> PrimitiveLikeTypes =
    [
        typeof(bool), typeof(byte), typeof(sbyte), typeof(char), typeof(decimal),
        typeof(double), typeof(float), typeof(int), typeof(uint), typeof(long),
        typeof(ulong), typeof(short), typeof(ushort), typeof(Guid), typeof(DateTime),
        typeof(DateTimeOffset), typeof(TimeSpan)
    ];

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        SanitizeObject(request!);
        return await next(cancellationToken);
    }

    private void SanitizeObject(object target)
    {
        var properties = target.GetType().GetProperties();

        foreach (var property in properties)
        {
            if (!property.CanRead) continue;

            if (property.PropertyType == typeof(string))
            {
                SanitizeStringProperty(target, property);
            }
            else if (typeof(IEnumerable<string>).IsAssignableFrom(property.PropertyType))
            {
                SanitizeStringListProperty(target, property);
            }
            else if (typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
            {
                SanitizeComplexListProperty(target, property);
            }
            else if (IsComplexType(property.PropertyType))
            {
                SanitizeComplexProperty(target, property);
            }
        }
    }

    private static bool IsComplexType(Type type)
    {
        if (type.IsPrimitive) return false;
        if (PrimitiveLikeTypes.Contains(type)) return false;
        if (type.IsEnum) return false;

        var underlyingType = Nullable.GetUnderlyingType(type);
        if (underlyingType is not null)
        {
            return IsComplexType(underlyingType);
        }

        return type.IsClass;
    }

    /// <summary>
    /// Strips suspicious SQL fragments from the given value, leaving the
    /// surrounding text intact.
    /// </summary>
    private static string StripSqlPatterns(string value) => SqlPatternRegex.Replace(value, string.Empty);

    private void SanitizeStringProperty(object target, PropertyInfo property)
    {
        if (!property.CanWrite) return;

        string? value = (string?)property.GetValue(target);
        if (value is null) return;

        property.SetValue(target, StripSqlPatterns(value));
    }

    private void SanitizeStringListProperty(object target, PropertyInfo property)
    {
        if (!property.CanWrite) return;

        var value = property.GetValue(target);
        if (value is not IEnumerable<string> stringList) return;

        var sanitizedList = stringList.Select(StripSqlPatterns).ToList();
        property.SetValue(target, sanitizedList);
    }

    private void SanitizeComplexListProperty(object target, PropertyInfo property)
    {
        var value = property.GetValue(target);
        if (value is not IEnumerable enumerable) return;

        foreach (var item in enumerable)
        {
            if (item is null) continue;
            SanitizeObject(item);
        }
    }

    private void SanitizeComplexProperty(object target, PropertyInfo property)
    {
        var value = property.GetValue(target);
        if (value is null) return;

        SanitizeObject(value);
    }
}