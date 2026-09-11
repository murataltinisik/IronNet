using System.Collections;
using System.Reflection;
using Ganss.Xss;
using IronNet.Core.Attributes;
using MediatR;

namespace IronNet.Behaviors;

/// <summary>
/// Automatically sanitizes every string (and string collection) property
/// on an incoming request, stripping potentially malicious HTML/script
/// content before the handler ever sees it. Recurses into nested objects
/// and collections of objects (e.g. a List&lt;SomeDto&gt; property), so
/// bulk/composite requests are sanitized just as thoroughly as flat ones.
/// </summary>
public class XssSanitizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : class
{
    // Types that should never be treated as "complex objects" to recurse
    // into — sanitizing these would either do nothing useful or throw.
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

    /// <summary>
    /// Sanitizes every relevant property on the given object. Called
    /// initially with the top-level request, and recursively with any
    /// nested objects or collection items found along the way.
    /// </summary>
    private void SanitizeObject(object target)
    {
        var properties = target.GetType().GetProperties();

        foreach (var property in properties)
        {
            if (!property.CanRead) continue;

            var allowedHtmlAttribute = property.GetCustomAttribute<AllowedHtmlAttribute>();
            var sanitizer = CreateSanitizer(allowedHtmlAttribute?.Tags);

            if (property.PropertyType == typeof(string))
            {
                SanitizeStringProperty(target, property, sanitizer);
            }
            else if (typeof(IEnumerable<string>).IsAssignableFrom(property.PropertyType))
            {
                SanitizeStringListProperty(target, property, sanitizer);
            }
            else if (typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
            {
                // A collection of complex objects (e.g. List<SomeDto>) —
                // recurse into each item individually.
                SanitizeComplexListProperty(target, property);
            }
            else if (IsComplexType(property.PropertyType))
            {
                // A single nested object (e.g. a property of type AddressDto) —
                // recurse directly into it.
                SanitizeComplexProperty(target, property);
            }
        }
    }

    /// <summary>
    /// Determines whether a type should be treated as a "complex" object
    /// worth recursing into, as opposed to a primitive/value type that
    /// sanitization doesn't apply to.
    /// </summary>
    private static bool IsComplexType(Type type)
    {
        if (type.IsPrimitive) return false;
        if (PrimitiveLikeTypes.Contains(type)) return false;
        if (type.IsEnum) return false;

        // Nullable<T> (e.g. int?) wraps a primitive — check the underlying type.
        var underlyingType = Nullable.GetUnderlyingType(type);
        if (underlyingType is not null)
        {
            return IsComplexType(underlyingType);
        }

        return type.IsClass;
    }

    private static HtmlSanitizer CreateSanitizer(string[]? allowedTags)
    {
        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();

        if (allowedTags is not null)
        {
            foreach (var tag in allowedTags)
            {
                sanitizer.AllowedTags.Add(tag);
            }
        }

        return sanitizer;
    }

    private void SanitizeStringProperty(object target, PropertyInfo property, HtmlSanitizer sanitizer)
    {
        if (!property.CanWrite) return;

        string? value = (string?)property.GetValue(target);
        if (value is null) return;

        string sanitizedValue = sanitizer.Sanitize(value);
        property.SetValue(target, sanitizedValue);
    }

    private void SanitizeStringListProperty(object target, PropertyInfo property, HtmlSanitizer sanitizer)
    {
        if (!property.CanWrite) return;

        var value = property.GetValue(target);
        if (value is not IEnumerable<string> stringList) return;

        var sanitizedList = stringList.Select(item => sanitizer.Sanitize(item)).ToList();
        property.SetValue(target, sanitizedList);
    }

    /// <summary>
    /// Recurses into each item of a collection of complex objects
    /// (e.g. List&lt;CreateBulkCategoryCommandItemDto&gt;), sanitizing
    /// every item's own properties in place.
    /// </summary>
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

    /// <summary>
    /// Recurses into a single nested object property (e.g. a property of
    /// type AddressDto), sanitizing its own properties in place.
    /// </summary>
    private void SanitizeComplexProperty(object target, PropertyInfo property)
    {
        var value = property.GetValue(target);
        if (value is null) return;

        SanitizeObject(value);
    }
}