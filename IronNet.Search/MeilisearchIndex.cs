using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using IronNet.Core.Search;
using Microsoft.Extensions.Options;

namespace IronNet.Search;

/// <summary>
/// Meilisearch (https://www.meilisearch.com): typo tolerance, ranking and
/// prefix search on a separate server. Searchable attributes are ordered by
/// weight and filters registered once, on first use. Writes are asynchronous
/// tasks on the server: a document is searchable a moment after IndexAsync.
/// </summary>
public sealed class MeilisearchIndex<T>(HttpClient http, IOptions<SearchOptions> options) : ISearchIndex<T> where T : class
{
    private static readonly SearchDocument<T> Map = SearchDocument<T>.Instance;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };
    private readonly SemaphoreSlim _setup = new(1, 1);
    private bool _ready;

    private string Uid => options.Value.IndexPrefix + Map.IndexName;

    public async Task IndexAsync(IEnumerable<T> documents, CancellationToken cancellationToken = default)
    {
        var batch = documents.Select(Map.ToJsonObject).ToList();
        if (batch.Count == 0) return;
        await EnsureSettingsAsync(cancellationToken);
        var key = JsonNamingPolicy.CamelCase.ConvertName(Map.Key.Name);
        await Send(HttpMethod.Post, $"indexes/{Uid}/documents?primaryKey={key}", batch, cancellationToken);
    }

    public async Task RemoveAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        var list = ids.ToList();
        if (list.Count == 0) return;
        await Send(HttpMethod.Post, $"indexes/{Uid}/documents/delete-batch", list, cancellationToken);
    }

    public async Task<SearchResult<T>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default)
    {
        var size = Math.Clamp(query.Size, 1, options.Value.MaxPageSize);
        var page = Math.Max(query.Page, 0);
        await EnsureSettingsAsync(cancellationToken);
        var body = new Dictionary<string, object?>
        {
            ["q"] = query.Text ?? "",
            ["offset"] = page * size,
            ["limit"] = size,
            ["showRankingScore"] = true,
            ["attributesToRetrieve"] = Map.Stored.Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToArray()
        };
        var filters = InMemorySearchIndex<T>.Filters(query);
        if (filters.Count > 0)
            body["filter"] = filters.Select(f => $"{JsonNamingPolicy.CamelCase.ConvertName(Property(f.Key))} = \"{f.Value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"").ToArray();

        using var response = await Send(HttpMethod.Post, $"indexes/{Uid}/search", body, cancellationToken, notFoundIsEmpty: true);
        if (response is null) return new SearchResult<T>([], 0, page, size);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var hits = new List<SearchHit<T>>();
        foreach (var hit in json.RootElement.GetProperty("hits").EnumerateArray())
        {
            var document = hit.Deserialize<T>(Json)!;
            var score = hit.TryGetProperty("_rankingScore", out var s) ? s.GetDouble() : 0;
            hits.Add(new SearchHit<T>(Map.IdOf(document), document, score));
        }
        var total = json.RootElement.TryGetProperty("estimatedTotalHits", out var t) ? t.GetInt64()
            : json.RootElement.TryGetProperty("totalHits", out var th) ? th.GetInt64() : hits.Count;
        return new SearchResult<T>(hits, total, page, size);
    }

    public async Task ReindexAsync(IAsyncEnumerable<T> documents, CancellationToken cancellationToken = default)
    {
        await Send(HttpMethod.Delete, $"indexes/{Uid}/documents", null, cancellationToken, notFoundIsEmpty: true);
        await foreach (var batch in documents.Chunk(1000).WithCancellation(cancellationToken))
            await IndexAsync(batch, cancellationToken);
    }

    private static string Property(string name) => Map.IsFilter(name, out var p) ? p.Name : name;

    private async Task EnsureSettingsAsync(CancellationToken cancellationToken)
    {
        if (_ready) return;
        await _setup.WaitAsync(cancellationToken);
        try
        {
            if (_ready) return;
            var settings = new
            {
                searchableAttributes = Map.Searchable.Select(s => JsonNamingPolicy.CamelCase.ConvertName(s.Property.Name)).ToArray(),
                filterableAttributes = Map.Filters.Select(f => JsonNamingPolicy.CamelCase.ConvertName(f.Name)).ToArray()
            };
            await Send(HttpMethod.Patch, $"indexes/{Uid}/settings", settings, cancellationToken);
            _ready = true;
        }
        finally
        {
            _setup.Release();
        }
    }

    private async Task<HttpResponseMessage?> Send(HttpMethod method, string path, object? body, CancellationToken cancellationToken, bool notFoundIsEmpty = false)
    {
        using var request = new HttpRequestMessage(method, new Uri(new Uri(options.Value.Url!.TrimEnd('/') + "/"), path));
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        if (!string.IsNullOrEmpty(options.Value.ApiKey)) request.Headers.Authorization = new("Bearer", options.Value.ApiKey);
        var response = await http.SendAsync(request, cancellationToken);
        if (notFoundIsEmpty && response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            response.Dispose();
            return null;
        }
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            response.Dispose();
            throw new SearchUnavailableException($"Meilisearch {method} {path}: {(int)response.StatusCode} {text}");
        }
        return response;
    }
}

/// <summary>The search server refused or failed a request.</summary>
public sealed class SearchUnavailableException(string message) : Exception(message);
