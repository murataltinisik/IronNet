using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using IronNet.Core.Attributes;

namespace IronNet.Behaviors.Internal;

/// <summary>
/// Visits every writable string (and string collection) on a request and its
/// nested objects, for XssSanitizationBehavior and SqlInjectionGuardBehavior.
/// <list type="bullet">
/// <item>Property lists are computed once per type and cached; reflection is
/// the expensive part and requests are hot paths.</item>
/// <item>Each object is visited once (reference cycles cannot recurse forever)
/// and depth is bounded.</item>
/// <item>Skipped: [NoSanitize] and [SensitiveData] properties (passwords,
/// tokens must reach the handler unchanged), indexers, binary data
/// (byte[], Stream), and collections of primitives.</item>
/// <item>String arrays, lists and other mutable string collections are
/// rewritten in place, so the property's declared type is respected
/// (assigning a List to a string[] property used to throw).</item>
/// </list>
/// </summary>
internal static class RequestWalker
{
    private const int MaxDepth = 32;

    private enum Kind { String, StringCollection, Complex, ComplexCollection }

    private sealed record Accessor(PropertyInfo Property, Kind Kind, string[]? AllowedHtmlTags);

    private static readonly ConcurrentDictionary<Type, Accessor[]> Cache = new();

    /// <summary>
    /// Calls <paramref name="rewrite"/>(propertyPath, value, allowedHtmlTags)
    /// for every string and stores the returned value when it differs.
    /// </summary>
    public static void Walk(object root, Func<string, string, string[]?, string> rewrite)
        => Visit(root, rewrite, string.Empty, new HashSet<object>(ReferenceEqualityComparer.Instance), 0);

    private static void Visit(object target, Func<string, string, string[]?, string> rewrite, string path, HashSet<object> seen, int depth)
    {
        if (depth > MaxDepth || !seen.Add(target)) return;

        foreach (var accessor in AccessorsOf(target.GetType()))
        {
            var property = accessor.Property;
            string propertyPath = path.Length == 0 ? property.Name : $"{path}.{property.Name}";
            object? value;

            try
            {
                value = property.GetValue(target);
            }
            catch (TargetInvocationException)
            {
                continue; // A computed property that throws is not input.
            }

            if (value is null) continue;

            switch (accessor.Kind)
            {
                case Kind.String when property.CanWrite:
                {
                    string original = (string)value;
                    string updated = rewrite(propertyPath, original, accessor.AllowedHtmlTags);
                    if (!ReferenceEquals(original, updated) && original != updated) property.SetValue(target, updated);
                    break;
                }
                case Kind.StringCollection:
                    RewriteCollection(target, property, value, propertyPath, accessor.AllowedHtmlTags, rewrite);
                    break;
                case Kind.Complex:
                    Visit(value, rewrite, propertyPath, seen, depth + 1);
                    break;
                case Kind.ComplexCollection when value is IEnumerable items:
                    int index = 0;
                    foreach (var item in items)
                    {
                        if (item is not null && IsComplex(item.GetType()))
                            Visit(item, rewrite, $"{propertyPath}[{index}]", seen, depth + 1);
                        index++;
                    }
                    break;
            }
        }
    }

    private static void RewriteCollection(object target, PropertyInfo property, object value, string path, string[]? tags,
        Func<string, string, string[]?, string> rewrite)
    {
        switch (value)
        {
            case string[] array:
                for (int i = 0; i < array.Length; i++)
                    if (array[i] is not null) array[i] = rewrite($"{path}[{i}]", array[i], tags);
                break;

            case IList<string> { IsReadOnly: false } list:
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is not null) list[i] = rewrite($"{path}[{i}]", list[i], tags);
                break;

            case IEnumerable<string> sequence when property.CanWrite:
                // Read-only or lazy sequences: replace the whole value, but only
                // with a type the property can actually hold.
                var rewritten = sequence.Select((s, i) => s is null ? s! : rewrite($"{path}[{i}]", s, tags)).ToList();
                if (property.PropertyType.IsAssignableFrom(typeof(List<string>)))
                    property.SetValue(target, rewritten);
                else if (property.PropertyType.IsAssignableFrom(typeof(string[])))
                    property.SetValue(target, rewritten.ToArray());
                break;
        }
    }

    private static Accessor[] AccessorsOf(Type type) => Cache.GetOrAdd(type, static t =>
    {
        bool classOptOut = t.GetCustomAttribute<NoSanitizeAttribute>(inherit: true) is not null;
        if (classOptOut) return [];

        var accessors = new List<Accessor>();

        foreach (var property in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0) continue;
            if (property.GetCustomAttribute<NoSanitizeAttribute>() is not null) continue;
            if (property.GetCustomAttribute<SensitiveDataAttribute>() is not null) continue;

            Type propertyType = property.PropertyType;
            string[]? tags = property.GetCustomAttribute<AllowedHtmlAttribute>()?.Tags;

            if (propertyType == typeof(string))
                accessors.Add(new Accessor(property, Kind.String, tags));
            else if (typeof(IEnumerable<string>).IsAssignableFrom(propertyType))
                accessors.Add(new Accessor(property, Kind.StringCollection, tags));
            else if (IsBinaryOrPrimitiveCollection(propertyType))
                continue;
            else if (typeof(IEnumerable).IsAssignableFrom(propertyType))
                accessors.Add(new Accessor(property, Kind.ComplexCollection, tags));
            else if (IsComplex(propertyType))
                accessors.Add(new Accessor(property, Kind.Complex, tags));
        }

        return accessors.ToArray();
    });

    private static bool IsBinaryOrPrimitiveCollection(Type type)
    {
        if (type == typeof(byte[]) || typeof(Stream).IsAssignableFrom(type)) return true;

        Type? element = type.IsArray
            ? type.GetElementType()
            : type.GetInterfaces().Append(type)
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                ?.GetGenericArguments()[0];

        return element is not null && element != typeof(string) && !IsComplex(element);
    }

    private static bool IsComplex(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;

        return !type.IsPrimitive
               && !type.IsEnum
               && type != typeof(string)
               && type != typeof(decimal)
               && type != typeof(Guid)
               && type != typeof(DateTime)
               && type != typeof(DateTimeOffset)
               && type != typeof(DateOnly)
               && type != typeof(TimeOnly)
               && type != typeof(TimeSpan)
               && type != typeof(Uri)
               && !typeof(Stream).IsAssignableFrom(type)
               && !typeof(Delegate).IsAssignableFrom(type)
               && type.Namespace?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) != true
               && (type.IsClass || type.IsInterface || (type.IsValueType && !type.IsPrimitive));
    }
}
