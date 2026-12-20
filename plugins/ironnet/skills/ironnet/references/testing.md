<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Testing with IronNetTestHost

## Testing

```csharp
await using var host = IronNetTestHost.Create(b => b
    .AddAssemblyOf<CreateProductCommand>()      // handlers, validators, job handlers
    .UseSqlite<AppDbContext>());               // real SQL, schema created, gone after the test

host.User.SignIn(TestUser.NewId(), permissions: ["Products.Create"]);
int id = await host.SendAsync(new CreateProductCommand { Name = "Pen" });   // authorization, validation, transaction…

Assert.Single(host.Mail.Sent);
host.Clock.Advance(TimeSpan.FromMinutes(5));
await host.RunDueJobsAsync();
```

`host.Client.IpAddress` for rate limits, `host.SetUserStatus(id, active: false)` for banned accounts,
`host.Localization.Add(key, text, "tr")`, `host.Recaptcha.Result`, `host.Storage`, `host.Tenant.Set("acme")`.
Anything registered through `b.Services` replaces the matching test double.
