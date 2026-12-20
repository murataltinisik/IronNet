# Writing tests for an IronNet project

`testing.md` lists the `IronNetTestHost` API. This file is how to set up and write the tests.

## The test project

One project next to the others: `{Ns}.Tests` (xUnit), referencing `{Ns}.Business` and
`{Ns}.Infrastructure`.

```bash
dotnet new xunit -n {Ns}.Tests -f net10.0
dotnet sln add {Ns}.Tests/{Ns}.Tests.csproj
dotnet add {Ns}.Tests reference {Ns}.Business {Ns}.Infrastructure
dotnet add {Ns}.Tests package IronNet.Testing
dotnet add {Ns}.Tests package Microsoft.EntityFrameworkCore.Sqlite
```

`IronNet.Testing` is test-only and not part of the `IronNet` meta package. Never reference it
from the API projects.

## A host per test class

```csharp
public sealed class ProductTests : IAsyncLifetime
{
    private IronNetTestHost _host = null!;

    public Task InitializeAsync()
    {
        _host = IronNetTestHost.Create(b =>
        {
            b.AddAssemblyOf<CreateProductCommand>()               // handlers, validators, job handlers
             .UseSqlite<ApplicationDbContext>();                   // real SQL in memory, schema created
            // What the project's DependencyInjection.cs registers and the host does not:
            b.Services.AddAutoMapper(_ => { }, typeof(CreateProductCommand).Assembly);
            b.Services.AddClassesWithAttribute<BusinessRuleAttribute>(typeof(CreateProductCommand).Assembly);
            b.Services.AddScoped<IProductRepository, ProductRepository>();
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();
}
```

- The host runs the real IronNet behaviors (`AddIronNetBehaviors`): authorization, validation,
  rate limit, caching, idempotency, transaction. The project's **own** behaviors (the template's
  `SessionBehavior`, `AuditBehavior`, `ApiKeyVerificationBehavior`) are not in it; test them apart.
- Each `SendAsync` is a new DI scope, like an HTTP request. Read or seed the database with
  `ScopeAsync(sp => …)`.
- Anything added through `b.Services` replaces the matching test double (mail, storage, clock…).
- The clock starts at 2026-01-01 09:00 UTC; move it with `_host.Clock.Advance(...)`.
- SQLite catches most query translation and key errors. SQL Server-only mappings (computed columns,
  `HasDefaultValueSql("NEWID()")`) can fail in `EnsureCreated`; give those tests a context option or
  test the rule without the database.

## What to test in a feature

```csharp
[Fact]
public async Task Create_needs_the_permission_and_a_valid_name()
{
    await Assert.ThrowsAsync<UnauthenticatedException>(() => _host.SendAsync(new CreateProductCommand { Name = "Pen" }));

    _host.User.SignIn(TestUser.NewId(), roles: ["SUPER_ADMIN"]);
    await Assert.ThrowsAsync<ForbiddenException>(() => _host.SendAsync(new CreateProductCommand { Name = "Pen" }));

    _host.User.WithPermissions("Products.Create");
    await Assert.ThrowsAsync<ValidationException>(() => _host.SendAsync(new CreateProductCommand { Name = "" }));

    var created = await _host.SendAsync(new CreateProductCommand { Name = "Pen", Price = 10 });
    await Assert.ThrowsAsync<ProductAlreadyExistsException>(() => _host.SendAsync(new CreateProductCommand { Name = "Pen", Price = 10 }));
}
```

Cover, for each feature:

1. **Access**: anonymous → `UnauthenticatedException`; signed in without the permission or role →
   `ForbiddenException`.
2. **Validation**: one invalid value per rule → `ValidationException`.
3. **Rules**: each business rule exception (duplicate, not found, state).
4. **Saved**: after a command, read the row back with `ScopeAsync`. A command whose change is not
   saved is the most common bug (a write in an `IRequest`).
5. **Per-user lists**: two users, rows for both; each sees only their own, also with a filter like
   `userId ne '…' or name contains ''`, and also on the second call (cache).
6. **Cache removal**: list, create, list again: the new row is there.
7. **Side effects**: `_host.Mail.Sent`, `_host.Jobs.Of<TJob>()` then `RunDueJobsAsync()`,
   `_host.Storage`, `_host.Sms.Sent`.

Language keys: the test localization returns the key when no text is added, so asserting on
`exception.Message == "Exceptions.Product.AlreadyExists"` checks the right key was used. Add texts
with `_host.Localization.Add(key, text, "tr")` when the text matters.

## Running

`dotnet test` from the solution folder. Tests do not need SQL Server or Redis. Keep the checker
(`/ironnet:check`) and the build without IRN warnings next to the tests: they find what tests rarely
cover (an unseeded permission, a key missing in one language).
