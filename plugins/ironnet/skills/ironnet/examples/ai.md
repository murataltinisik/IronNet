# AI: read a mail into data, search the help pages by meaning

API and settings in `references/ai.md`.

```csharp
// Program.cs
builder.Services.AddIronNetAI(builder.Configuration).AddEfVectorStore<AppDbContext>();
// OnModelCreating: modelBuilder.ApplyIronNetVectors();   then: dotnet ef migrations add Vectors
```

```json
"IronNet": { "Services": { "AI": {
  "Provider": "Anthropic", "Model": "claude-opus-5-5", "LightModel": "claude-haiku-5-5",
  "Embeddings": { "Provider": "OpenAI", "Model": "text-embedding-3-small" }
} } }
```

Keys go to `.env` (`IronNet__Services__AI__ApiKey=…`, `IronNet__Services__AI__Embeddings__ApiKey=…`) or a vault,
never to `appsettings.json`. Anthropic has no embeddings: they come from OpenAI or Ollama.

## Typed data from a mail

```csharp
public sealed record InvoiceDraft(string? Number, string? SupplierTaxNumber, decimal? Total, DateOnly? Date);

[RequirePermission("Invoices.Create")]
[ConsumesQuota("AiRequests")]               // every call is billed by the provider
[RateLimit(10, 60)]
public class ReadInvoiceMailCommand : ICommand<InvoiceDraft> { public string MailBody { get; set; } = ""; }

public class ReadInvoiceMailHandler(IAiAssistant ai) : IRequestHandler<ReadInvoiceMailCommand, InvoiceDraft>
{
    public async Task<InvoiceDraft> Handle(ReadInvoiceMailCommand request, CancellationToken cancellationToken)
    {
        var draft = await ai.ExtractAsync<InvoiceDraft>(request.MailBody, "Dates are dd.MM.yyyy; amounts use a decimal comma.",
            cancellationToken);
        // The model can be wrong: check like user input before saving anything.
        if (draft.SupplierTaxNumber is { } vkn && !TurkishIds.IsValidVkn(vkn)) draft = draft with { SupplierTaxNumber = null };
        return draft;   // shown to the user to confirm, not saved here
    }
}
```

`ClassifyAsync(text, ["Invoice", "Refund", "Other"])` routes mails, `SummarizeAsync` and `TranslateAsync` use the
light model. A wrong label throws `AiResponseException` (502), never a guess.

## Help pages searched by meaning

Index in the command that saves the page (the transaction saves the vectors with it):

```csharp
await index.IndexAsync("help", page.Id.ToString(), $"{page.Title}\n\n{page.Body}", new { page.Slug }, cancellationToken);
// delete command: await index.RemoveAsync("help", page.Id.ToString(), cancellationToken);
```

The embedding call runs inside the command; for long texts or bulk re-indexing, queue a background job that indexes
and then calls `IUnitOfWork.SaveChangesAsync` (no command transaction runs in a job).

```csharp
[RequirePermission("Help.Read")]
[Cacheable("Help-ask-{Question}")]
public class AskHelpQuery : IRequest<SemanticAnswer> { public string Question { get; set; } = ""; }
// handler: return await index.AnswerAsync("help", request.Question, top: 5, cancellationToken);
```

The index does not know permissions. When some records are private, filter `SearchAsync` hits by what the user may
see before showing them or answering from them, and in multi-tenant apps use one collection per tenant
(`$"help:{tenant.TenantId}"`).

Tests: `new AiAssistant(fakeChat)` with a fake `IChatClient`, or register fakes before `AddIronNetAI`; no test
calls a real model.
