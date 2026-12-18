using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using IronNet.Core.Search;

namespace IronNet.Search;

/// <summary>What the attributes of <typeparamref name="T"/> say about indexing it.</summary>
public sealed class SearchDocument<T> where T : class
{
    public static SearchDocument<T> Instance { get; } = new();

    public string IndexName { get; }
    public PropertyInfo Key { get; }
    public IReadOnlyList<(PropertyInfo Property, double Weight)> Searchable { get; }
    public IReadOnlyList<PropertyInfo> Filters { get; }
    /// <summary>Everything written to the index: key, searchable, filters and stored.</summary>
    public IReadOnlyList<PropertyInfo> Stored { get; }

    private SearchDocument()
    {
        var type = typeof(T);
        IndexName = type.GetCustomAttribute<SearchIndexAttribute>()?.Name ?? type.Name.ToLowerInvariant();
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0).ToList();
        Key = properties.FirstOrDefault(p => p.IsDefined(typeof(SearchKeyAttribute)))
              ?? properties.FirstOrDefault(p => p.Name == "Id")
              ?? throw new InvalidOperationException($"{type.Name}: no Id property and no [SearchKey].");

        var searchable = properties.Where(p => p.IsDefined(typeof(SearchableAttribute)))
            .Select(p => (p, p.GetCustomAttribute<SearchableAttribute>()!.Weight)).ToList();
        // Without attributes every string property is searched alike.
        if (searchable.Count == 0) searchable = properties.Where(p => p.PropertyType == typeof(string) && p != Key).Select(p => (p, 1d)).ToList();
        Searchable = searchable.OrderByDescending(s => s.Item2).ToList();
        Filters = properties.Where(p => p.IsDefined(typeof(SearchFilterAttribute))).ToList();
        Stored = new[] { Key }.Concat(Searchable.Select(s => s.Property)).Concat(Filters)
            .Concat(properties.Where(p => p.IsDefined(typeof(SearchStoredAttribute)))).Distinct().ToList();
    }

    public string IdOf(T document) => Text(Key.GetValue(document)) ?? throw new InvalidOperationException($"{typeof(T).Name}: the search key is empty.");

    public bool IsFilter(string name, out PropertyInfo property)
    {
        property = Filters.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))!;
        return property is not null;
    }

    /// <summary>A copy holding only the indexed properties, so nothing else leaks into results.</summary>
    public T Trim(T document)
    {
        var copy = (T)Activator.CreateInstance(typeof(T), nonPublic: true)!;
        foreach (var p in Stored.Where(p => p.CanWrite)) p.SetValue(copy, p.GetValue(document));
        return copy;
    }

    /// <summary>The indexed properties as a JSON object with camelCase names.</summary>
    public Dictionary<string, object?> ToJsonObject(T document)
        => Stored.ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name), p => p == Key ? IdOf(document) : p.GetValue(document));

    public static string? Text(object? value) => value switch
    {
        null => null,
        string s => s,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    /// <summary>
    /// Lower case without accents, with Turkish letters folded (ı İ ş ğ ü ö ç),
    /// so "Istanbul", "İSTANBUL" and "istanbul" match, and words of letters and digits.
    /// </summary>
    public static IEnumerable<string> Words(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            folded.Append(c switch { 'ı' or 'I' or 'İ' => 'i', _ => char.ToLowerInvariant(c) });
        }
        var word = new StringBuilder();
        foreach (var c in folded.ToString())
        {
            if (char.IsLetterOrDigit(c)) { word.Append(c); continue; }
            if (word.Length > 0) { yield return word.ToString(); word.Clear(); }
        }
        if (word.Length > 0) yield return word.ToString();
    }
}
