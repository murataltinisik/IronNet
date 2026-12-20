using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;

namespace IronNet.AI;

/// <summary>An embedded chunk in "VectorEntries".</summary>
public sealed class VectorEntry
{
    public Guid Id { get; set; }
    public string Collection { get; set; } = "";
    public string SourceId { get; set; } = "";
    public int Chunk { get; set; }
    public string Text { get; set; } = "";
    /// <summary>float32 values, little-endian.</summary>
    public byte[] Vector { get; set; } = [];
    public string? Metadata { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Keeps embeddings in your database and scores them in process: fine up to tens of thousands of chunks per
/// collection. Changes go into the DbContext; your SaveChanges (or unit of work) commits them with the record.
/// </summary>
public sealed class EfVectorStore<TContext>(TContext context, TimeProvider? time = null) : IVectorStore where TContext : DbContext
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private DbSet<VectorEntry> Set => context.Set<VectorEntry>();

    public async Task ReplaceAsync(string collection, string sourceId, IReadOnlyList<VectorRecord> chunks, CancellationToken cancellationToken = default)
    {
        await RemoveAsync(collection, sourceId, cancellationToken);
        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var c in chunks)
            Set.Add(new VectorEntry
            {
                Id = Guid.NewGuid(), Collection = collection, SourceId = sourceId, Chunk = c.Chunk, Text = c.Text,
                Vector = MemoryMarshal.AsBytes(c.Vector.AsSpan()).ToArray(), Metadata = c.Metadata, UpdatedAt = now,
            });
    }

    public async Task RemoveAsync(string collection, string sourceId, CancellationToken cancellationToken = default)
    {
        var old = await Set.Where(e => e.Collection == collection && e.SourceId == sourceId).ToListAsync(cancellationToken);
        // Chunks added earlier in this unit of work are not in the database yet.
        old.AddRange(Set.Local.Where(e => e.Collection == collection && e.SourceId == sourceId && !old.Contains(e)));
        Set.RemoveRange(old);
    }

    public async Task<IReadOnlyList<VectorMatch>> SearchAsync(string collection, float[] query, int top, CancellationToken cancellationToken = default)
    {
        // Only ids and vectors are read for scoring; texts are loaded for the winners.
        var scored = new List<(Guid Id, double Score)>();
        await foreach (var row in Set.AsNoTracking().Where(e => e.Collection == collection)
                           .Select(e => new { e.Id, e.Vector }).AsAsyncEnumerable().WithCancellation(cancellationToken))
            scored.Add((row.Id, Vectors.Cosine(query, MemoryMarshal.Cast<byte, float>(row.Vector).ToArray())));
        var best = scored.OrderByDescending(s => s.Score).Take(top).ToList();
        var ids = best.Select(b => b.Id).ToList();
        var rows = await Set.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, cancellationToken);
        return best.Where(b => rows.ContainsKey(b.Id)).Select(b =>
        {
            var e = rows[b.Id];
            return new VectorMatch(new VectorRecord(e.Collection, e.SourceId, e.Chunk, e.Text,
                MemoryMarshal.Cast<byte, float>(e.Vector).ToArray(), e.Metadata), b.Score);
        }).ToList();
    }
}
