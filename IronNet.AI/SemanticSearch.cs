using System.Collections.Concurrent;
using System.Numerics.Tensors;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IronNet.AI;

/// <summary>One embedded chunk of a source record.</summary>
public sealed record VectorRecord(string Collection, string SourceId, int Chunk, string Text, float[] Vector, string? Metadata = null);

public sealed record VectorMatch(VectorRecord Record, double Score);

/// <summary>
/// Where embeddings live. The in-memory store is for tests and small, rebuildable data; the EF store keeps them
/// in your database and scores in process. For millions of rows implement this over pgvector, SQL Server's
/// vector type, Qdrant or Azure AI Search.
/// </summary>
public interface IVectorStore
{
    /// <summary>Replaces every chunk of the source with <paramref name="chunks"/>.</summary>
    Task ReplaceAsync(string collection, string sourceId, IReadOnlyList<VectorRecord> chunks, CancellationToken cancellationToken = default);
    Task RemoveAsync(string collection, string sourceId, CancellationToken cancellationToken = default);
    /// <summary>Best chunks first, by cosine similarity.</summary>
    Task<IReadOnlyList<VectorMatch>> SearchAsync(string collection, float[] query, int top, CancellationToken cancellationToken = default);
}

public sealed class InMemoryVectorStore : IVectorStore
{
    private readonly ConcurrentDictionary<(string Collection, string Source), IReadOnlyList<VectorRecord>> _rows = new();

    public Task ReplaceAsync(string collection, string sourceId, IReadOnlyList<VectorRecord> chunks, CancellationToken cancellationToken = default)
    {
        _rows[(collection, sourceId)] = chunks;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string collection, string sourceId, CancellationToken cancellationToken = default)
    {
        _rows.TryRemove((collection, sourceId), out _);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<VectorMatch>> SearchAsync(string collection, float[] query, int top, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<VectorMatch> matches = _rows.Where(r => r.Key.Collection == collection).SelectMany(r => r.Value)
            .Select(r => new VectorMatch(r, Vectors.Cosine(query, r.Vector)))
            .OrderByDescending(m => m.Score).Take(top).ToList();
        return Task.FromResult(matches);
    }
}

internal static class Vectors
{
    public static double Cosine(float[] a, float[] b)
        => a.Length == b.Length && a.Length > 0 ? TensorPrimitives.CosineSimilarity(a, b) : 0;
}

/// <summary>A found record: its best chunk and that chunk's score.</summary>
public sealed record SemanticHit(string Id, double Score, string Text, string? Metadata);

public sealed record SemanticAnswer(string Text, IReadOnlyList<SemanticHit> Sources);

/// <summary>Search your records by meaning ("iade süresi" finds "cayma hakkı 14 gün"), and answer from them.</summary>
public interface ISemanticIndex
{
    /// <summary>
    /// Chunks and embeds the text and replaces the record's earlier chunks. Call it when the record is created or
    /// changed (from a domain event handler or a job), and <see cref="RemoveAsync"/> when it is deleted.
    /// </summary>
    Task IndexAsync(string collection, string id, string text, object? metadata = null, CancellationToken cancellationToken = default);
    Task RemoveAsync(string collection, string id, CancellationToken cancellationToken = default);
    /// <summary>One hit per record, best first; hits below <paramref name="minScore"/> (cosine, 0–1) are left out.</summary>
    Task<IReadOnlyList<SemanticHit>> SearchAsync(string collection, string query, int top = 5, double minScore = 0.3, CancellationToken cancellationToken = default);
    /// <summary>
    /// Answers the question only from the best chunks and cites them as [id]; says so when they do not contain the
    /// answer. Filter by permission before showing the sources: the index does not know who may see what.
    /// </summary>
    Task<SemanticAnswer> AnswerAsync(string collection, string question, int top = 5, CancellationToken cancellationToken = default);
}

public sealed class SemanticIndex(IEmbeddingGenerator<string, Embedding<float>> embeddings, IVectorStore store, IChatClient chat,
    IOptions<AiOptions> options) : ISemanticIndex
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task IndexAsync(string collection, string id, string text, object? metadata = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var chunks = TextChunker.Split(text, options.Value.ChunkCharacters, options.Value.ChunkOverlap);
        if (chunks.Count == 0)
        {
            await store.RemoveAsync(collection, id, cancellationToken);
            return;
        }
        var vectors = await embeddings.GenerateAsync(chunks, cancellationToken: cancellationToken);
        string? meta = metadata is null ? null : JsonSerializer.Serialize(metadata, metadata.GetType(), Json);
        var records = chunks.Select((c, i) => new VectorRecord(collection, id, i, c, vectors[i].Vector.ToArray(), meta)).ToList();
        await store.ReplaceAsync(collection, id, records, cancellationToken);
    }

    public Task RemoveAsync(string collection, string id, CancellationToken cancellationToken = default)
        => store.RemoveAsync(collection, id, cancellationToken);

    public async Task<IReadOnlyList<SemanticHit>> SearchAsync(string collection, string query, int top = 5, double minScore = 0.3,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        top = Math.Clamp(top, 1, 100);
        var vector = (await embeddings.GenerateAsync([query], cancellationToken: cancellationToken))[0].Vector.ToArray();
        // Several chunks of one record can win; ask for more so "top" still means records.
        var matches = await store.SearchAsync(collection, vector, top * 4, cancellationToken);
        return matches.Where(m => m.Score >= minScore)
            .GroupBy(m => m.Record.SourceId).Select(g => g.First())
            .Take(top)
            .Select(m => new SemanticHit(m.Record.SourceId, m.Score, m.Record.Text, m.Record.Metadata))
            .ToList();
    }

    public async Task<SemanticAnswer> AnswerAsync(string collection, string question, int top = 5, CancellationToken cancellationToken = default)
    {
        var hits = await SearchAsync(collection, question, top, cancellationToken: cancellationToken);
        if (hits.Count == 0) return new SemanticAnswer("", hits);
        string sources = string.Join("\n\n", hits.Select(h => $"<source id=\"{h.Id}\">\n{h.Text}\n</source>"));
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "Answer the user's question using only the sources below, and cite each source you use as [id]. " +
                "If the sources do not contain the answer, say that you could not find it. Answer in the question's language.\n\n" + sources),
            new(ChatRole.User, question),
        };
        var response = await chat.GetResponseAsync(messages, cancellationToken: cancellationToken);
        return new SemanticAnswer(response.Text.Trim(), hits);
    }
}
