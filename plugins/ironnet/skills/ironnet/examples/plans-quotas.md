# Plans, quotas and a usage bar

A SaaS limit: free owners create 20 invoices a month, pro owners unlimited, exports only on pro.
API and settings in `references/turkiye.md` → Plans, subscriptions and quotas.

```csharp
// Program.cs
builder.Services.AddIronNetBilling<AppDbContext>(builder.Configuration);
builder.Services.AddScoped<IUsageCounter, UserCounter>();        // live counts ("Users"), not uses per month
// OnModelCreating: modelBuilder.ApplyIronNetBilling();   then: dotnet ef migrations add Billing
```

```json
"IronNet": { "Services": { "Billing": {
  "DefaultPlan": "free",
  "Plans": {
    "free": { "Limits": { "Invoices": 20, "Users": 2 } },
    "pro":  { "Price": 499, "Currency": "TRY", "Interval": "Month", "TrialDays": 14, "Features": [ "Exports" ],
              "Limits": { "Invoices": -1, "Users": 25 } }
  }
} } }
```

## The limited command

```csharp
[RequirePermission("Invoices.Create")]
[ConsumesQuota("Invoices")]                 // 402 past the limit; a failed command gives the unit back
[CacheRemove("Invoices", true)]
public class CreateInvoiceCommand : ICommand<Guid> { /* fields */ }

[RequirePermission("Invoices.List")]
[RequiresPlanFeature("Exports")]            // 402 on plans without the feature
public class ExportInvoicesQuery : IRequest<FileResult> { }
```

Do not count with `CountAsync` in the handler and throw: two parallel requests would both pass. The quota
behavior does one atomic `UPDATE … WHERE Used + 1 <= limit` inside the command's transaction.

A deleted invoice gives its unit back in the delete command's handler:

```csharp
await quotas.ReleaseAsync("Invoices", 1, cancellationToken);
```

## A live count

```csharp
public sealed class UserCounter(IUserRepository users) : IUsageCounter
{
    public string Metric => "Users";
    // ownerId is the tenant id (or the user id without multi-tenancy): see ISubscriptionOwner
    public async Task<long> CountAsync(string ownerId, CancellationToken cancellationToken = default)
        => await users.CountAsync(predicate: u => u.TenantId == ownerId, cancellationToken: cancellationToken);
}
```

`[ConsumesQuota("Users")]` on `CreateUserCommand` then checks `count + 1 <= limit`.

## The usage bar ("3 of 20 invoices")

```csharp
[RequirePermission("Subscription.Read")]
public class GetMyUsageQuery : IRequest<UsageResponse> { }

public class GetMyUsageHandler(ISubscriptions subscriptions, IQuotas quotas) : IRequestHandler<GetMyUsageQuery, UsageResponse>
{
    public async Task<UsageResponse> Handle(GetMyUsageQuery request, CancellationToken cancellationToken)
    {
        var state = await subscriptions.CurrentAsync(cancellationToken);
        var usages = await quotas.UsagesAsync(cancellationToken);   // Metric, Used, Limit (null = unlimited)
        return new UsageResponse { Plan = state.Plan.Code, Status = state.Status, Usages = usages };
    }
}
```

The Client shows a 402 as "upgrade your plan" (`Exceptions.Plan.FeatureRequired`, `Exceptions.Quota.Exceeded`
in every `lang/*.json`), and plan names come from `Plans.{code}` keys.
