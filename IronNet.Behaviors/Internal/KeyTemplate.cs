using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace IronNet.Behaviors.Internal;

/// <summary>
/// Replaces "{PropertyName}" placeholders in cache key templates with the
/// request's values: "Products:{Page}:{Size}" → "Products:2:20".
/// Values are formatted with the invariant culture so the key does not change
/// with the server's language, and an unknown placeholder is left as-is
/// (visible in the key instead of crashing).
/// </summary>
internal static partial class KeyTemplate
{
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new();

    public static string Resolve(string template, object request)
    {
        if (!template.Contains('{')) return template;

        Type type = request.GetType();

        return Placeholder().Replace(template, match =>
        {
            string name = match.Groups[1].Value;
            var property = Properties.GetOrAdd((type, name), key => key.Item1.GetProperty(key.Item2));
            object? value = property?.GetValue(request);

            return value switch
            {
                null => property is null ? match.Value : string.Empty,
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty
            };
        });
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
