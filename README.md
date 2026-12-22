<p align="center"><img src="assets/icon.png" width="96" alt="IronNet"></p>

<h1 align="center">IronNet</h1>

<p align="center">Building blocks for secure .NET 10 Web APIs with MediatR and EF Core.</p>

<p align="center">
  <a href="https://www.nuget.org/packages/IronNet"><img src="https://img.shields.io/nuget/v/IronNet.svg?label=NuGet" alt="NuGet"></a>
  <a href="https://github.com/murataltinisik/IronNet/actions/workflows/ci.yml"><img src="https://github.com/murataltinisik/IronNet/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="MIT"></a>
</p>

<p align="center">
  <a href="https://murataltinisik.github.io/IronNet.Documentation/">Documentation</a> ·
  <a href="GUIDE.md">Guide</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="https://github.com/murataltinisik/IronNet.TestAPI">Web API template</a>
</p>

---

IronNet gives an ASP.NET Core Web API the parts every API needs, done once and done safely: a MediatR
request pipeline (authorization, validation, rate limiting, caching, transactions, auditing),
repositories with soft delete and paging, JWT with rotating refresh tokens, Argon2id and AES-256-GCM,
localization, mail, storage, background jobs, an outbox, and modules for Turkish e-invoices,
payments and cargo. A request declares what it needs; the pipeline enforces it.

```csharp
[RequirePermission("Products.Create")]
[RateLimit(10, 60)]
public record CreateProductCommand(string Name, decimal Price) : ICommand<ProductDto>;
```

## Install

```bash
dotnet add package IronNet          # every module
dotnet add package IronNet.Jwt      # or only the ones you need
```

47 packages, all with the same version, on [nuget.org](https://www.nuget.org/profiles/altnsk.murat).
Every module depends only on `IronNet.Core`.

## Start a project

| Way | |
|---|---|
| [IronNet Studio](https://murataltinisik.github.io/IronNet.Documentation/download/) | Desktop IDE: new project wizard, Generator, modules panel, database and Redis tools |
| [Web API template](https://github.com/murataltinisik/IronNet.TestAPI) | A ready API with users, roles, permissions, sessions and audit logs (75 endpoints) |
| [IronNet Client](https://github.com/murataltinisik/IronNet.Client) | React admin panel for the template |
| [Claude skill](GUIDE.md#claude-skill) | `/plugin marketplace add murataltinisik/ironnet`, then `/ironnet:new-project` |

## Modules

| Area | Packages |
|---|---|
| Pipeline and data | `Core`, `Behaviors`, `Data`, `BackgroundJobs`, `BackgroundJobs.Hangfire`, `Messaging.RabbitMq`, `Messaging.AzureServiceBus` |
| Security | `Jwt`, `Security`, `Authentication` (external logins, passkeys), `Recaptcha`, `Secrets.Vault`, `Secrets.AzureKeyVault` |
| Web | `Web`, `Middleware`, `Http`, `Versioning`, `OpenApi`, `Localization`, `MultiTenancy`, `Telemetry` |
| Caching and storage | `Caching.Redis`, `Caching.Memory`, `Storage`, `Storage.S3`, `Storage.Azure`, `Imaging` |
| Messages | `Mail.Smtp`, `Mail.Templates`, `Messaging` (SMS, push), `Notifications`, `Webhooks` |
| Data tools | `DataExchange` (CSV, Excel), `Search`, `Reports`, `Documents` (PDF), `AI` |
| Türkiye | `Turkiye` (TCKN, VKN, IBAN, TCMB rates), `Payments` (iyzico, PayTR, Stripe), `EInvoice`, `EInvoice.Integrators`, `Shipping` |
| Other | `GeoLocation`, `Ssh`, `Utilities`, `Testing`, analyzers |

Every package is described in the [documentation](https://murataltinisik.github.io/IronNet.Documentation/modules/)
and, with code, in the [guide](GUIDE.md).

## Development

```bash
dotnet build IronNet.sln
dotnet test IronNet.Tests
```

See [CONTRIBUTING.md](CONTRIBUTING.md). Report security issues privately as described in
[SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE) © Murat Altınışık

Third-party packages keep their own licenses. MediatR is not MIT: RPL-1.5 or Lucky Penny Software's
[commercial license](https://luckypennysoftware.com/license), which has a free edition for small companies and individuals.
