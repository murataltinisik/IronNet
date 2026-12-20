<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# AI: Claude, OpenAI, Ollama, the assistant and semantic search

## AI (Claude, OpenAI, Ollama)

`IronNet.AI` builds on Microsoft.Extensions.AI: the configured model is an `IChatClient` (Claude through the official
Anthropic SDK, OpenAI or any OpenAI-compatible server, Ollama), so everything written for `IChatClient` (tools,
structured output, middleware) works with it.

```json
"IronNet": { "Services": { "AI": {
  "Provider": "Anthropic",
  "Model": "claude-opus-5-5",
  "LightModel": "claude-haiku-5-5",
  "Embeddings": { "Provider": "Ollama", "Model": "bge-m3", "Endpoint": "http://localhost:11434" }
} } }
```

```csharp
builder.Services.AddIronNetAI(builder.Configuration)
    .AddEfVectorStore<AppDbContext>();          // optional: embeddings in the database
// OnModelCreating, with AddEfVectorStore: modelBuilder.ApplyIronNetVectors();
```

- **Keys:** `ApiKey` belongs in a secret vault or an environment variable, never in `appsettings.json`. With Anthropic
  and no `ApiKey`, the SDK reads `ANTHROPIC_API_KEY`. OpenAI needs a key unless `Endpoint` points to a local server.
- **Options:** `Provider` (`Anthropic`, `OpenAI`, `Ollama`), `Model` (Anthropic default `claude-opus-5-5`; required for
  the others), `LightModel` (summaries, classification, translation), `Endpoint` (OpenAI-compatible base URL, Ollama
  URL, or a proxy for Anthropic), `MaxOutputTokens` (16000), `Embeddings` (`Provider` OpenAI or Ollama, `Model`,
  `ApiKey`, `Endpoint`; Anthropic has no embeddings), `ChunkCharacters` (1500), `ChunkOverlap` (200).
- **Registered:** `IChatClient` with tool calls, logging and OpenTelemetry (`IronNet.AI` source), the light model as a
  keyed `IChatClient` (`AiKeys.Light`), `IAiAssistant`, and with embeddings `IEmbeddingGenerator<string, Embedding<float>>`
  and `ISemanticIndex`. An `IChatClient` you register before `AddIronNetAI` wins.

`IAiAssistant` covers the everyday calls:

```csharp
public sealed class ReadInvoiceMailHandler(IAiAssistant ai) : IRequestHandler<ReadInvoiceMailCommand, InvoiceDraft>
{
    public async Task<InvoiceDraft> Handle(ReadInvoiceMailCommand request, CancellationToken cancellationToken)
    {
        // The record's JSON schema is the response format; validate the result like user input.
        var draft = await ai.ExtractAsync<InvoiceDraft>(request.MailBody, cancellationToken: cancellationToken);
        string kind = await ai.ClassifyAsync(request.MailBody, ["Invoice", "Refund", "Other"], cancellationToken: cancellationToken);
        return draft with { Kind = kind };
    }
}
```

`AskAsync(prompt, instructions)`, `ExtractAsync<T>`, `SummarizeAsync(text, maxWords, language)`,
`ClassifyAsync(text, labels)` (returns one of the labels exactly, otherwise `AiResponseException`, 502) and
`TranslateAsync(text, language)` (keeps `{0}` placeholders and markup). The last three use `LightModel` when it is set.

**Semantic search** finds records by meaning ("kaç günde iade" finds "cayma hakkı 14 gün"):

```csharp
await index.IndexAsync("products", product.Id.ToString(), $"{product.Name}\n{product.Description}", new { product.CategoryId });
var hits = await index.SearchAsync("products", "su geçirmez yürüyüş ayakkabısı", top: 10);   // Id, Score, Text, Metadata
var answer = await index.AnswerAsync("faq", "Ürünü kaç gün içinde iade edebilirim?");       // Text with [id] citations, Sources
```

Text is cut into overlapping chunks (`TextChunker.Split`), embedded and stored; `IndexAsync` replaces a record's
earlier chunks and `RemoveAsync` drops them. Index when the record changes: in the same command (the command's
transaction saves the `EfVectorStore` rows with the record), or in a background job for bulk re-indexing, which then
calls `IUnitOfWork.SaveChangesAsync` itself because no command transaction runs there.
Search returns one hit per record above `minScore` (cosine, default 0.3). `AnswerAsync` answers only from the best
chunks, cites them as `[id]` and says so when they do not hold the answer. The index does not know permissions:
filter hits by what the user may see, and use one collection per tenant (`$"products:{tenantId}"`) in multi-tenant apps.

Stores: `InMemoryVectorStore` (default; tests and small data rebuilt at start) and `EfVectorStore<TContext>`
(`VectorEntries`, vectors as float32 bytes, scored in process: fine up to tens of thousands of chunks per collection;
its changes are saved by your SaveChanges). For larger data implement `IVectorStore` over pgvector, SQL Server's vector
type, Qdrant or Azure AI Search.

Costs: every call is billed by the provider. Put `[ConsumesQuota("AiRequests")]` on commands that call the model to cap
use per plan, and `[RateLimit]` on public ones. Tests: register a fake `IChatClient` / `IEmbeddingGenerator` before
`AddIronNetAI`, or use `new AiAssistant(fakeChat)` directly.
