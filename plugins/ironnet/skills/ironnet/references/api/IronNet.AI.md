<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.AI

## Registration

- `ModelBuilder ApplyIronNetVectors(this ModelBuilder modelBuilder)`
- `IronNetAiBuilder AddIronNetAI(this IServiceCollection services, IConfiguration configuration)`: The configured model (options "IronNet:Services:AI") as `IChatClient` with logging and tool calls, the light model under `Light`, `IAiAssistant`, and, when Embeddings are configured, `IEmbeddingGenerator` and `ISemanticIndex` over an in-memory store (`.AddEfVectorStore<AppDbContext>()` for the database). Clients you register yourself before this call win.

## `IAiAssistant`

Everyday model calls without building chat messages yourself.

- `Task<string> AskAsync(string prompt, string? instructions = null, CancellationToken cancellationToken = default)`: One question, one answer. `instructions` become the system prompt.
- `Task<T> ExtractAsync<T>(string text, string? instructions = null, CancellationToken cancellationToken = default)`: Typed data from free text (an invoice mail into an `InvoiceDraft`): the type's JSON schema is sent as the response format. Validate the result as you would user input.
- `Task<string> SummarizeAsync(string text, int maxWords = 100, string? language = null, CancellationToken cancellationToken = default)`: Uses the light model when configured.
- `Task<string> ClassifyAsync(string text, IReadOnlyList<string> labels, string? instructions = null, CancellationToken cancellationToken = default)`: One of `labels`, exactly as given. Uses the light model when configured.
- `Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken cancellationToken = default)`: Keeps placeholders like {0} and markup. Uses the light model when configured.

## `IVectorStore`

Where embeddings live. The in-memory store is for tests and small, rebuildable data; the EF store keeps them in your database and scores in process. For millions of rows implement this over pgvector, SQL Server's vector type, Qdrant or Azure AI Search.

- `Task ReplaceAsync(string collection, string sourceId, IReadOnlyList<VectorRecord> chunks, CancellationToken cancellationToken = default)`: Replaces every chunk of the source with `chunks`.
- `Task RemoveAsync(string collection, string sourceId, CancellationToken cancellationToken = default)`
- `Task<IReadOnlyList<VectorMatch>> SearchAsync(string collection, float[] query, int top, CancellationToken cancellationToken = default)`: Best chunks first, by cosine similarity.

## `ISemanticIndex`

Search your records by meaning ("iade süresi" finds "cayma hakkı 14 gün"), and answer from them.

- `Task IndexAsync(string collection, string id, string text, object? metadata = null, CancellationToken cancellationToken = default)`: Chunks and embeds the text and replaces the record's earlier chunks. Call it when the record is created or changed (from a domain event handler or a job), and `RemoveAsync` when it is deleted.
- `Task RemoveAsync(string collection, string id, CancellationToken cancellationToken = default)`
- `Task<IReadOnlyList<SemanticHit>> SearchAsync(string collection, string query, int top = 5, double minScore = 0.3, CancellationToken cancellationToken = default)`: One hit per record, best first; hits below `minScore` (cosine, 0–1) are left out.
- `Task<SemanticAnswer> AnswerAsync(string collection, string question, int top = 5, CancellationToken cancellationToken = default)`: Answers the question only from the best chunks and cites them as [id]; says so when they do not contain the answer. Filter by permission before showing the sources: the index does not know who may see what.
