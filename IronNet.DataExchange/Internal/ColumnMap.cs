using System.Collections.Concurrent;
using System.Reflection;
using IronNet.Core.Interfaces;

namespace IronNet.DataExchange.Internal;

/// <summary>One exchanged property: its reflection handles and attribute settings.</summary>
internal sealed class Column
{
    public required PropertyInfo Property { get; init; }
    public required string Name { get; init; }
    public string? HeaderKey { get; init; }
    public string? Format { get; init; }
    public bool Required { get; init; }

    /// <summary>The property type without Nullable&lt;&gt;, which is what the converter works with.</summary>
    public required Type ValueType { get; init; }

    /// <summary>Whether an empty cell may be stored (reference types and Nullable&lt;&gt;).</summary>
    public required bool AcceptsNull { get; init; }

    public bool CanRead => Property.GetMethod is { IsPublic: true };
    public bool CanWrite => Property.SetMethod is { IsPublic: true };

    /// <summary>
    /// The header shown in files. A header key without a translation is shown
    /// as written, so the attribute also works as a plain title without any
    /// language file.
    /// </summary>
    public string HeaderText(ILocalizationService? localization)
    {
        if (HeaderKey is null) return Name;
        string? translated = localization?.Translate(HeaderKey);
        return string.IsNullOrEmpty(translated) ? HeaderKey : translated;
    }

    /// <summary>Every header text an import accepts for this column: property name, key and translations.</summary>
    public IEnumerable<string> Aliases(ILocalizationService? localization)
    {
        yield return Name;
        if (HeaderKey is null) yield break;
        yield return HeaderKey;
        yield return HeaderText(localization);
    }
}

/// <summary>
/// The columns of a row type, built once per type: reflection and attribute
/// reads happen on the first import/export of the type, not per row.
/// </summary>
internal static class ColumnMap
{
    private static readonly ConcurrentDictionary<Type, Column[]> _cache = new();

    public static Column[] For(Type type) => _cache.GetOrAdd(type, Build);

    private static Column[] Build(Type type)
    {
        var columns = new List<(Column Column, int Order, int Index)>();
        PropertyInfo[] properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        for (int i = 0; i < properties.Length; i++)
        {
            PropertyInfo property = properties[i];
            if (property.GetIndexParameters().Length > 0) continue;
            if (property.IsDefined(typeof(ExchangeIgnoreAttribute), inherit: true)) continue;

            Type? underlying = Nullable.GetUnderlyingType(property.PropertyType);
            Type valueType = underlying ?? property.PropertyType;

            // Collections, navigation properties and other complex values have no
            // single-cell representation; they are skipped rather than written as
            // their type name.
            if (!ValueConverter.IsSupported(valueType)) continue;

            var attribute = property.GetCustomAttribute<ExchangeColumnAttribute>(inherit: true);
            columns.Add((new Column
            {
                Property = property,
                Name = property.Name,
                HeaderKey = string.IsNullOrWhiteSpace(attribute?.Header) ? null : attribute.Header,
                Format = attribute?.Format,
                Required = attribute?.Required ?? false,
                ValueType = valueType,
                AcceptsNull = underlying is not null || !valueType.IsValueType
            }, attribute?.Order ?? int.MaxValue, i));
        }

        return columns
            .OrderBy(c => c.Order)
            .ThenBy(c => c.Index)
            .Select(c => c.Column)
            .ToArray();
    }
}
