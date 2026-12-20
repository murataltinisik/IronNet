# A complete feature: Products

The shape every feature follows (see `../references/conventions.md`). `{Ns}` is the solution's
root namespace. Update, Restore and GetById follow Create and Delete.

## Entity: `{Ns}.Entity/Product.cs`

```csharp
using IronNet.Core.Entity;

namespace {Ns}.Entity;

public class Product : Entity<Guid>
{
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
}
```

## Infrastructure

```csharp
// Configurations/ProductConfiguration.cs
public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.Name);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Price).HasPrecision(18, 2);
        builder.Property(x => x.IsActive).IsRequired().HasDefaultValue(true);
        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

// Persistence/ApplicationDbContext.cs
public DbSet<Product> Products { get; set; }

// Persistence/Repositories/ProductRepository.cs
public class ProductRepository : AsyncRepository<ApplicationDbContext, Product, Guid>, IProductRepository
{
    public ProductRepository(ApplicationDbContext context) : base(context) { }
}

// DependencyInjection.cs
services.AddScoped<IProductRepository, ProductRepository>();

// Seed/AuthorizationSeed.cs: new fixed ids, never regenerated
new("6f1c2a9e-0b7d-4d38-9a51-2f0e8c4b7d11", "Products.Create", "Create products"),
new("0c8e4b52-7a1f-4e69-b3d2-91a5f6c0e823", "Products.Delete", "Delete products"),
new("a47d9e10-3c25-4b8f-8e6a-5d2b0f9c1a34", "Products.List", "List products"),
```

## Business: `Features/Products/`

```csharp
// DataAccess/Repositories/Interfaces/IProductRepository.cs
public interface IProductRepository : IAsyncRepository<Product, Guid> { }

// Exceptions/ProductNotFoundException.cs (AlreadyExists the same way)
public class ProductNotFoundException : SafeException
{
    public ProductNotFoundException(string message) : base(message) { }
}

// Rules/ProductBusinessRules.cs
[BusinessRule]
public class ProductBusinessRules(ILocalizationService localization, IProductRepository products)
{
    public async Task<Product> MustBeByIdAsync(Guid id, bool withDeleted = false, CancellationToken cancellationToken = default)
        => await products.GetByIdAsync(id, withDeleted, cancellationToken: cancellationToken)
           ?? throw new ProductNotFoundException(localization.Translate("Exceptions.Product.NotFound"));

    public async Task CannotBeDuplicateByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        if (await products.GetSingleAsync(predicate: x => x.Name == name, cancellationToken: cancellationToken) is not null)
            throw new ProductAlreadyExistsException(localization.Translate("Exceptions.Product.AlreadyExists"));
    }
}

// Commands/Create/CreateProductCommand.cs
[AuditLog(action: ActionLogType.Create)]
[CacheRemove("Products", true)]
[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]
[RequirePermission("Products.Create")]
public class CreateProductCommand : ICommand<CreateProductResponse>
{
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}

// Commands/Create/CreateProductCommandValidator.cs
public class CreateProductCommandValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductCommandValidator(ILocalizationService localization)
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage(localization.Translate("Validations.Product.Name.Required"))
            .MaximumLength(200).WithMessage(localization.Translate("Validations.Product.Name.MaxLength"));
        RuleFor(x => x.Price).GreaterThan(0).WithMessage(localization.Translate("Validations.Product.Price.Invalid"));
    }
}

// Commands/Create/CreateProductHandler.cs: no SaveChangesAsync, the transaction behavior saves
public class CreateProductHandler(IProductRepository products, ProductBusinessRules rules, IMapper mapper)
    : IRequestHandler<CreateProductCommand, CreateProductResponse>
{
    public async Task<CreateProductResponse> Handle(CreateProductCommand request, CancellationToken cancellationToken)
    {
        await rules.CannotBeDuplicateByNameAsync(request.Name, cancellationToken);
        Product product = mapper.Map<Product>(request);
        await products.AddAsync(product, cancellationToken);
        return mapper.Map<CreateProductResponse>(product);
    }
}

// Commands/Delete/DeleteProductHandler.cs: soft delete
Product product = await rules.MustBeByIdAsync(request.Id, cancellationToken: cancellationToken);
await products.DeleteAsync(product, cancellationToken: cancellationToken);

// Queries/ProductQueryFields.cs: DTO names; nothing secret
public static class ProductQueryFields
{
    public static readonly QueryFields<Product> Fields = new QueryFields<Product>()
        .Field("name", x => x.Name)
        .Field("price", x => x.Price)
        .Field("isActive", x => x.IsActive)
        .Field("createdAt", x => x.CreatedAt);
}

// Queries/GetPaginate/GetPaginateProductQuery.cs
[SkipRateLimit]
[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]
[RequirePermission("Products.List")]
[Cacheable("Products-page-{Page}-size-{Size}", 30)]   // filter and sort are hashed into the key
public class GetPaginateProductQuery : IPaginatedRequest, IRequest<PaginateResponse<GetPaginateProductQueryItemDto>>, IFilterableRequest
{
    public string? Filter { get; set; }
    public string? Sort { get; set; }
}

// Queries/GetPaginate/GetPaginateProductHandler.cs
Paginate<Product, Guid> page = await products.PaginateAsync(
    page: request.Page,
    size: request.Size,
    predicate: ProductQueryFields.Fields.Filter(request.Filter),
    orderBy: ProductQueryFields.Fields.Sort(request.Sort) ?? (x => x.OrderByDescending(x => x.CreatedAt)),
    cancellationToken: cancellationToken);
return mapper.Map<PaginateResponse<GetPaginateProductQueryItemDto>>(page);

// Queries/GetPaginate/GetPaginateProductQueryValidator.cs
public class GetPaginateProductQueryValidator : PaginationValidator<GetPaginateProductQuery>
{
    public GetPaginateProductQueryValidator(ILocalizationService localization) : base(localization) { }
}

// Mappings/ProductProfile.cs
public class ProductProfile : Profile
{
    public ProductProfile()
    {
        CreateMap<CreateProductCommand, Product>();
        CreateMap<Product, CreateProductResponse>();
        CreateMap<Product, DeleteProductResponse>();
        CreateMap<Product, GetPaginateProductQueryItemDto>();
        CreateMap<Paginate<Product, Guid>, PaginateResponse<GetPaginateProductQueryItemDto>>();
    }
}
```

## API: `Controllers/ProductsController.cs`

```csharp
/// <summary>Products in the catalog.</summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class ProductsController(IMediator mediator) : ControllerBase
{
    /// <summary>Returns one page of products. Cached.</summary>
    /// <param name="page">Page number, starting at 1.</param>
    /// <param name="size">Items per page, at most 100.</param>
    /// <param name="filter">Optional filter, e.g. <c>price ge 100 and isActive eq true</c>.</param>
    /// <param name="sort">Optional sort fields, "-" for descending, e.g. <c>-createdAt</c>.</param>
    /// <response code="200">The page.</response>
    /// <response code="400">Page or size is invalid, or the filter or sort is invalid.</response>
    /// <response code="401">No valid access token.</response>
    /// <response code="403">The caller lacks the SUPER_ADMIN / SYSTEM_MANAGER role or the Products.List permission.</response>
    [HttpGet("page/{page}/size/{size}")]
    public async Task<IActionResult> GetPaginate([FromRoute] int page, [FromRoute] int size,
        [FromQuery] string? filter = null, [FromQuery] string? sort = null, CancellationToken cancellationToken = default)
        => Ok(await mediator.Send(new GetPaginateProductQuery { Page = page, Size = size, Filter = filter, Sort = sort }, cancellationToken));

    /// <summary>Creates a product.</summary>
    /// <response code="200">The product was created.</response>
    /// <response code="400">Validation failed or a product with this name exists.</response>
    /// <response code="401">No valid access token.</response>
    /// <response code="403">The caller lacks the SUPER_ADMIN / SYSTEM_MANAGER role or the Products.Create permission.</response>
    /// <response code="429">Too many requests from this client.</response>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateProductCommand command, CancellationToken cancellationToken = default)
        => Ok(await mediator.Send(command, cancellationToken));

    /// <summary>Deletes a product (soft delete; it can be restored).</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id, CancellationToken cancellationToken = default)
    {
        await mediator.Send(new DeleteProductCommand { Id = id }, cancellationToken);
        return NoContent();
    }
}
```

## Language keys: every `lang/*.json`

```json
"Exceptions": { "Product": { "NotFound": "Product not found.", "AlreadyExists": "A product with this name already exists." } },
"Validations": { "Product": { "Name": { "Required": "Name is required.", "MaxLength": "Name can be at most 200 characters." }, "Price": { "Invalid": "Price must be greater than zero." } } }
```

Then: `dotnet ef migrations add AddProducts -p {Ns}.Infrastructure -s {Ns}` and `dotnet build`.
