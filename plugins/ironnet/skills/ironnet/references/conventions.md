# Conventions of an IronNet Web API

These are the conventions of the IronNet Web API template. A project made from it uses them;
follow what the project's own existing features do when they differ.

## Projects

| Project | Holds |
|---|---|
| `{Ns}` (API) | `Program.cs`, `Controllers/`, `Middlewares/`, `lang/{code}.json`, `.env`, `appsettings.json` |
| `{Ns}.Entity` | Entities (`: Entity<Guid>`) and `Enums/` |
| `{Ns}.Business` | `Features/`, `DataAccess/Repositories/Interfaces/`, `DataAccess/Services/`, `Behaviors/`, `Common/Validators/`, `CacheKeys.cs`, `DependencyInjection.cs` |
| `{Ns}.Infrastructure` | `Persistence/ApplicationDbContext.cs`, `Persistence/Repositories/`, `Configurations/`, `Seed/AuthorizationSeed.cs`, `DependencyInjection.cs`, `Migrations/` |

`Entity<T>` already gives `Id`, `CreatedAt`, `UpdatedAt`, `IsDeleted`, `DeletedAt` and domain
events. Do not declare them again.

## One feature

`Business/Features/{Plural}/`:

```
Commands/Create/   Create{E}Command.cs  Create{E}CommandValidator.cs  Create{E}Handler.cs  Create{E}Response.cs
Commands/Update/   …same four files
Commands/Delete/   …
Commands/Restore/  …
Queries/GetById/   Get{E}ByIdQuery.cs  …Handler.cs  …Response.cs
Queries/GetPaginate/  GetPaginate{E}Query.cs  …Handler.cs  …QueryItemDto.cs  …QueryValidator.cs
Queries/{E}QueryFields.cs      fields clients may filter and sort on
Rules/{E}BusinessRules.cs      [BusinessRule]: MustBeByIdAsync, CannotBeDuplicate…Async, MustBeDeleted
Exceptions/{E}NotFoundException.cs …   : SafeException
Mappings/{E}Profile.cs          AutoMapper: command → entity, entity → responses, Paginate → PaginateResponse
```

- Validators, handlers and `[BusinessRule]` classes are found by assembly scanning: no registration.
- Repository: `I{E}Repository : IAsyncRepository<{E}, Guid>` in Business, and
  `{E}Repository : AsyncRepository<ApplicationDbContext, {E}, Guid>` in Infrastructure, registered
  in `Infrastructure/DependencyInjection.cs` (`services.AddScoped<I{E}Repository, {E}Repository>()`).
- EF: `{E}Configuration : IEntityTypeConfiguration<{E}>` in `Configurations/` (table name,
  lengths, indexes, `HasQueryFilter(x => !x.IsDeleted)`) and a `DbSet<{E}>` in `ApplicationDbContext`.

## Attributes on requests

Permission names are `{Plural}.{Action}` with the feature's plural, the same names IronNet Studio's
Generator writes: `Create`, `Update`, `Delete`, `Restore`, **`List`** (paged lists and lookups),
**`Read`** (one record), and the command's own name for others (`Users.UpdatePassword`,
`ApiKeys.Regenerate`). Never a write permission on a read (`Orders.Delete` to list orders).

```csharp
[AuditLog(action: ActionLogType.Create)]         // Create / Update / Delete / Restore
[CacheRemove("{Plural}", true)]                  // every command: drops all cached pages (prefix)
[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]
[RequirePermission("{Plural}.Create")]           // {Plural}.Create|Update|Delete|Restore
public class Create{E}Command : ICommand<Create{E}Response> { … }

[SkipRateLimit]
[RequireRole("SUPER_ADMIN", "SYSTEM_MANAGER")]
[RequirePermission("{Plural}.List")]             // lists and lookups; one record: {Plural}.Read
[Cacheable("{Plural}-page-{Page}-size-{Size}", 30)]   // minutes; PerUser = true for per-user data
public class GetPaginate{E}Query : IPaginatedRequest, IRequest<PaginateResponse<GetPaginate{E}QueryItemDto>>, IFilterableRequest
```

The `[Cacheable]` key must start with the `[CacheRemove]` prefix, or commands leave stale pages.

## Controllers

```csharp
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class {Plural}Controller(IMediator mediator) : ControllerBase
```

| Action | Route | Returns |
|---|---|---|
| GetPaginate | `GET page/{page}/size/{size}?filter=&sort=` | `Ok` |
| GetById | `GET {id}` | `Ok` |
| Create | `POST` (`[FromBody]`; `[FromForm]` + `[Consumes("multipart/form-data")]` for uploads) | `Ok` |
| Update | `PUT {id}`, sets `command.Id = id` | `Accepted` |
| Delete | `DELETE {id}` (soft delete) | `NoContent` |
| Restore | `PATCH {id}/restore` | `Accepted` |

Every action has XML docs: `<summary>`, `<param>`, and `<response>` for 200/202/204, 400, 401, 403
(name the role and permission), and 429 on commands.

## Language keys

`lang/{code}.json`, in every language file:

- `Exceptions.{E}.NotFound`, `Exceptions.{E}.AlreadyExists`, `Exceptions.{E}.NotDeleted`
- `Validations.{E}.{Property}.Required|MaxLength|Invalid…`

Insert keys into the existing JSON text. Do not rewrite the whole file with a serializer, which
reformats it. A key must not appear twice in one object.

## Feature checklist

1. Entity (+ enums) in `{Ns}.Entity`
2. Configuration + `DbSet`
3. Repository interface + implementation + DI registration
4. Commands / queries with attributes, validators, handlers, responses
5. `QueryFields`, rules, exceptions, AutoMapper profile
6. Controller with XML docs
7. Language keys in every `lang/*.json`
8. Permission rows in `AuthorizationSeed.cs` with new fixed ids (never change existing ids)
9. Migration: `dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`
10. `dotnet build` without IRN warnings
