# File upload: a document attached to an entity

The controller turns `IFormFile` into a plain stream (rule 7: no ASP.NET types in Business), the
command saves it through `IStorageService`, the entity keeps the `RelativePath`. The rest of the
feature (rules, list, permissions, language keys) is as in `feature.md`.

## Limits to set first

- The template caps every request body at **3 MB** (`ConfigureKestrel` → `MaxRequestBodySize` in
  `Program.cs`). The upload action raises it with `[RequestSizeLimit]`; keep it a little above the
  storage limit.
- Storage refuses files above `MaxFileSizeBytes` (10 MB by default) and blocked extensions.
  Executables (MZ / ELF / Mach-O content) are refused under any name, whatever the settings.
- Give each upload an allow-list. Configuration arrays are **added** to the defaults, so set lists in
  code:

```csharp
// {Ns}/Program.cs, after AddIronNetStorage
builder.Services.PostConfigure<StorageOptions>(o =>
{
    o.AllowedExtensions = ["pdf", "png", "jpg", "jpeg"];
    o.MaxFileSizeBytes = 20 * 1024 * 1024;
});
```

## Entity

```csharp
public class ContractDocument : Entity<Guid>
{
    public Guid ContractId { get; set; }
    public string FileName { get; set; } = string.Empty;      // the user's name, shown in lists
    public string RelativePath { get; set; } = string.Empty;  // where storage put it; survives moving RootPath
    public long FileSize { get; set; }
    public string ContentType { get; set; } = string.Empty;
}
```

## Command and handler

```csharp
[AuditLog(action: ActionLogType.Create)]
[CacheRemove("ContractDocuments", true)]
[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]
[RequirePermission("ContractDocuments.Create")]
public class UploadContractDocumentCommand : ICommand<UploadContractDocumentResponse>
{
    public Guid ContractId { get; set; }
    public Stream Content { get; set; } = Stream.Null;        // pipeline behaviors skip streams
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
}

public class UploadContractDocumentCommandValidator : AbstractValidator<UploadContractDocumentCommand>
{
    public UploadContractDocumentCommandValidator(ILocalizationService localization)
    {
        RuleFor(x => x.FileName).NotEmpty().WithMessage(localization.Translate("Validations.ContractDocument.File.Required"))
            .MaximumLength(255).WithMessage(localization.Translate("Validations.ContractDocument.File.NameTooLong"));
    }
}

public class UploadContractDocumentHandler(IStorageService storage, IContractDocumentRepository documents,
    ContractBusinessRules contracts, IMapper mapper)
    : IRequestHandler<UploadContractDocumentCommand, UploadContractDocumentResponse>
{
    public async Task<UploadContractDocumentResponse> Handle(UploadContractDocumentCommand request, CancellationToken cancellationToken)
    {
        await contracts.MustBeByIdAsync(request.ContractId, cancellationToken: cancellationToken);

        var id = Guid.NewGuid();
        // Extension, size, content signature and virus scanners are checked here; a refused file
        // throws FileValidationException (400) with a localized message and nothing is stored.
        // subFolder is one level: "contracts", not "contracts/{id}".
        FileResult file = await storage.SaveAsync(request.Content, request.FileName, id.ToString(), "contracts", cancellationToken);

        var document = new ContractDocument
        {
            Id = id, ContractId = request.ContractId, FileName = request.FileName,
            RelativePath = file.RelativePath, FileSize = file.FileSize, ContentType = request.ContentType
        };
        try
        {
            await documents.AddAsync(document, cancellationToken);
        }
        catch
        {
            await storage.DeleteAsync(file.RelativePath, cancellationToken);   // no file without its row
            throw;
        }
        return mapper.Map<UploadContractDocumentResponse>(document);
    }
}
```

The row is saved after the handler by the transaction; if that fails the file stays behind. For
files that matter, remove orphans in a recurring job (files under `contracts/` with no row).

## Controller

```csharp
/// <summary>Uploads a document for a contract (PDF or image, at most 20 MB).</summary>
/// <response code="200">The document was stored.</response>
/// <response code="400">No file, the type is not allowed, the content does not match it, or it is too large.</response>
/// <response code="401">No valid access token.</response>
/// <response code="403">The caller lacks the role or the ContractDocuments.Create permission.</response>
/// <response code="413">The request body is larger than the endpoint accepts.</response>
[HttpPost("{contractId}/documents")]
[Consumes("multipart/form-data")]
[RequestSizeLimit(21 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 21 * 1024 * 1024)]
public async Task<IActionResult> Upload([FromRoute] Guid contractId, IFormFile file, CancellationToken cancellationToken = default)
{
    await using Stream content = file.OpenReadStream();
    return Ok(await mediator.Send(new UploadContractDocumentCommand
    {
        ContractId = contractId, Content = content, FileName = file.FileName, ContentType = file.ContentType
    }, cancellationToken));
}

/// <summary>Downloads a document.</summary>
[HttpGet("documents/{id}/download")]
public async Task<IActionResult> Download([FromRoute] Guid id, CancellationToken cancellationToken = default)
{
    var file = await mediator.Send(new DownloadContractDocumentQuery { Id = id }, cancellationToken);
    return File(file.Content, file.ContentType, file.FileName);
}
```

The download query (`[RequirePermission("ContractDocuments.Read")]`, not cached: a stream cannot be
cached) loads the row, then `storage.GetAsync(row.RelativePath)`; a missing file is a
`NotFoundException`. On S3 / Azure, `storage.GetUrlAsync(row.RelativePath, TimeSpan.FromMinutes(10),
row.FileName)` gives a short-lived link instead of streaming through the API.

## Language keys

`Validations.ContractDocument.File.Required`, `Validations.ContractDocument.File.NameTooLong`, plus
the storage keys every project has (`Exceptions.Storage.ExtensionNotAllowed`, `FileTooLarge`,
`ContentMismatch`, `Infected`). For images, `SaveImageAsync` (IronNet.Imaging, `files.md`)
re-encodes them and removes the GPS position and other metadata.
