namespace IronNet.Core.Search;

/// <summary>
/// Full-text search over documents of one type: products by name and
/// description, users by name and e-mail. The provider (in memory, Meilisearch)
/// is chosen in configuration; the code only sees this interface.
/// </summary>
public interface ISearchIndex<TDocument> where TDocument : class
{
    /// <summary>Adds or replaces documents (by their key).</summary>
    Task IndexAsync(IEnumerable<TDocument> documents, CancellationToken cancellationToken = default);

    Task RemoveAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every word of the text must match (the last one as a prefix, for
    /// search-as-you-type); fields with a higher weight rank first. Results hold
    /// the key and the indexed fields only: load the entity for the rest.
    /// </summary>
    Task<SearchResult<TDocument>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>Removes everything and indexes <paramref name="documents"/> again (recovery, first setup).</summary>
    Task ReindexAsync(IAsyncEnumerable<TDocument> documents, CancellationToken cancellationToken = default);
}

/// <param name="Text">What the user typed; empty lists everything that passes the filters.</param>
/// <param name="Page">Zero-based page.</param>
/// <param name="Size">Hits per page, capped by the provider's MaxPageSize.</param>
/// <param name="Filters">Equality filters on [SearchFilter] properties (property name → value).</param>
public sealed record SearchQuery(string? Text, int Page = 0, int Size = 20, IReadOnlyDictionary<string, string>? Filters = null);

public sealed record SearchResult<TDocument>(IReadOnlyList<SearchHit<TDocument>> Hits, long Total, int Page, int Size);

public sealed record SearchHit<TDocument>(string Id, TDocument Document, double Score);

/// <summary>A searched property; a higher weight ranks matches in it first (name 3, description 1).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SearchableAttribute(double weight = 1) : Attribute
{
    public double Weight { get; } = weight;
}

/// <summary>A property results can be filtered on (category, tenant, status).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SearchFilterAttribute : Attribute;

/// <summary>Stored in the index and returned with hits, but not searched (price, image URL).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SearchStoredAttribute : Attribute;

/// <summary>The document key when it is not the Id property.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SearchKeyAttribute : Attribute;

/// <summary>The index name; the type name in lower case by default.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SearchIndexAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
