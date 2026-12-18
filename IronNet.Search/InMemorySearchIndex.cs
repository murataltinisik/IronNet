using System.Collections.Concurrent;
using IronNet.Core.Search;
using Microsoft.Extensions.Options;

namespace IronNet.Search;

/// <summary>
/// The index inside the process: for tests, development and small data sets
/// (a few thousand documents). Lost on restart; reindex at startup.
/// </summary>
public sealed class InMemorySearchIndex<T>(IOptions<SearchOptions> options) : ISearchIndex<T> where T : class
{
    private sealed record Entry(T Document, long Order, (string[] Words, double Weight)[] Fields, Dictionary<string, string?> Filters);

    private static readonly SearchDocument<T> Map = SearchDocument<T>.Instance;
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    private long _order;

    public Task IndexAsync(IEnumerable<T> documents, CancellationToken cancellationToken = default)
    {
        foreach (var document in documents)
        {
            var id = Map.IdOf(document);
            var fields = Map.Searchable.Select(s => (SearchDocument<T>.Words(SearchDocument<T>.Text(s.Property.GetValue(document))).ToArray(), s.Weight)).ToArray();
            var filters = Map.Filters.ToDictionary(f => f.Name, f => SearchDocument<T>.Text(f.GetValue(document)), StringComparer.OrdinalIgnoreCase);
            _entries[id] = new Entry(Map.Trim(document), Interlocked.Increment(ref _order), fields, filters);
        }
        return Task.CompletedTask;
    }

    public Task RemoveAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        foreach (var id in ids) _entries.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public Task<SearchResult<T>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default)
    {
        var size = Math.Clamp(query.Size, 1, options.Value.MaxPageSize);
        var page = Math.Max(query.Page, 0);
        var words = SearchDocument<T>.Words(query.Text).ToArray();
        var filters = Filters(query);

        var matches = new List<(string Id, Entry Entry, double Score)>();
        foreach (var (id, entry) in _entries)
        {
            if (filters.Any(f => !string.Equals(entry.Filters.GetValueOrDefault(f.Key), f.Value, StringComparison.OrdinalIgnoreCase))) continue;
            var score = 0d;
            var all = true;
            for (var i = 0; i < words.Length && all; i++)
            {
                var last = i == words.Length - 1;
                var best = 0d;
                foreach (var (fieldWords, weight) in entry.Fields)
                foreach (var w in fieldWords)
                {
                    // Exact words count double; prefixes only for the word being typed.
                    var s = w == words[i] ? weight * 2 : last && w.StartsWith(words[i], StringComparison.Ordinal) ? weight : 0;
                    if (s > best) best = s;
                }
                if (best == 0) all = false;
                score += best;
            }
            if (all) matches.Add((id, entry, score));
        }

        var hits = matches.OrderByDescending(m => m.Score).ThenBy(m => m.Entry.Order)
            .Skip(page * size).Take(size)
            .Select(m => new SearchHit<T>(m.Id, m.Entry.Document, m.Score)).ToList();
        return Task.FromResult(new SearchResult<T>(hits, matches.Count, page, size));
    }

    public async Task ReindexAsync(IAsyncEnumerable<T> documents, CancellationToken cancellationToken = default)
    {
        _entries.Clear();
        await foreach (var batch in documents.Chunk(500).WithCancellation(cancellationToken))
            await IndexAsync(batch, cancellationToken);
    }

    internal static IReadOnlyDictionary<string, string> Filters(SearchQuery query)
    {
        if (query.Filters is null) return new Dictionary<string, string>();
        foreach (var name in query.Filters.Keys)
            if (!Map.IsFilter(name, out _)) throw new ArgumentException($"{typeof(T).Name}.{name} is not a [SearchFilter] property.", nameof(query));
        return query.Filters;
    }
}
