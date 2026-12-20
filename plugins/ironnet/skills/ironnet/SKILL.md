---
name: ironnet
description: Builds and changes .NET 10 Web APIs on the IronNet framework (MediatR + EF Core). Use whenever a project references IronNet packages (IronNet.Core, IronNet.Behaviors, IronNet.Data, IronNet.Storage, IronNet.Jwt…), has `using IronNet` in its code, follows the IronNet Web API layout (Business/Features/<Plural>/Commands|Queries|Rules), or the user asks for IronNet features, endpoints, entities, permissions, caching, filtering, storage, payments, e-invoices or other IronNet packages.
---

# IronNet

IronNet is a set of building blocks for secure .NET 10 Web APIs: a MediatR request pipeline driven
by attributes on the request (authorization, validation, rate limit, caching, transaction, audit),
EF Core repositories with soft delete and paging, and packages for auth, storage, mail, messaging,
payments and Turkish e-invoices.

## Rules that are not optional

1. **Writes are `ICommand<TResponse>`, reads are `IRequest<TResponse>`.** Every command runs in one
   transaction and is saved after its handler. Handlers and repositories never call
   `SaveChangesAsync`. A write in a plain `IRequest` is never saved.
2. **Behavior comes from attributes on the request, not code in the handler**:
   `[RequireRole]`, `[RequirePermission]`, `[AllowAnonymousRequest]`, `[Cacheable]`, `[CacheRemove]`,
   `[AuditLog]`, `[RateLimit]`/`[SkipRateLimit]`, `[Idempotent]`, `[RequireRecaptcha]`. See
   `references/pipeline.md`.
3. **Errors users may see are `SafeException` subclasses** (400). Messages come from
   `ILocalizationService.Translate("Exceptions.<Entity>.<Case>")`. Every new key goes into **every**
   `lang/*.json` file.
4. **Every new permission is seeded** with a fixed id (the project's `AuthorizationSeed.cs`), or nobody can call the endpoint.
5. **Lists take `?filter=&sort=` through `QueryFields<T>`**. Only listed fields can be used, so never
   list secrets or hashes. A list limited to the caller must pass that limit as the scope:
   `Fields.Filter(request.Filter, x => x.UserId == userId)`. Its cache key must use `PerUser = true`.
6. **Secrets are never in `appsettings.json`**: environment variables such as
   `IronNet__Services__Jwt__Secret`. Settings are validated at startup.
7. **Keep the Business layer free of ASP.NET types**. Controllers turn `IFormFile`, headers and routes
   into plain request properties (for example a `Stream`, file name and content type).

## Workflow

- **New project:** follow `references/new-project.md`. There is no `dotnet new` template; a project
  is a renamed copy of the Web API template. If the user has IronNet Studio, its wizard does it.
- **In a project made from the IronNet Web API template**, read `references/template.md` first:
  auth, users, roles, sessions, API keys, audit, logs and backups already exist.
- **Admin panel (`<Name>.Client`, React):** read `references/client.md`. After a backend feature,
  add its screen there only when the user asks.
- **New feature or endpoint:** follow `references/conventions.md` and its checklist. A complete
  feature is in `examples/feature.md`.
- **Before using an IronNet API you have not used in this project**, read its reference. Do not
  guess method names from other frameworks.
- **Before finishing**, check `references/pitfalls.md` for the packages you touched.
- **Build** with `dotnet build`. The IronNet analyzers (IRN001–IRN006) flag cache keys that name
  missing properties, `[Idempotent]` without `IIdempotentRequest`, and similar mistakes. Treat their
  warnings as errors.

## References

| File | Read it for |
|---|---|
| `references/new-project.md` | Creating a project: Studio's wizard, or the same steps by hand |
| `references/template.md` | What the Web API template already has: routes, roles, services, behaviors, Program.cs, .env |
| `references/client.md` | The IronNet Client: API calls, layout, permissions, texts, adding a screen |
| `references/conventions.md` | Project layout, naming, the files of a feature, the checklist |
| `references/pitfalls.md` | Mistakes that compile but fail at run time |
| `references/setup.md` | Package list, `Program.cs`, every configuration section and default |
| `references/pipeline.md` | Behavior order, attributes, input guards, API keys, validation messages, analyzers |
| `references/data.md` | Filtering/sorting, cursor paging, outbox, encryption, history, tenants, search, workflows, CSV/Excel, KVKK |
| `references/auth.md` | 2FA, sessions and devices, external logins, passkeys, impersonation |
| `references/messaging.md` | Background jobs, mail templates, notifications, SMS/push, webhooks, reports |
| `references/web.md` | Outgoing HTTP, ETags, API versions, OpenAPI, runtime settings, feature flags, telemetry |
| `references/files.md` | S3/Azure storage, upload checks, images |
| `references/turkiye.md` | TCKN/VKN/IBAN validators, Money and TCMB rates, iyzico/PayTR/Stripe, e-Fatura/e-Arşiv |
| `references/testing.md` | `IronNetTestHost`: requests through the real pipeline with fakes |
