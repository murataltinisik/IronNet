---
name: ironnet
description: Builds and changes .NET 10 Web APIs on the IronNet framework (MediatR + EF Core). Use whenever a project references IronNet packages (IronNet.Core, IronNet.Behaviors, IronNet.Data, IronNet.Storage, IronNet.Jwt…), has `using IronNet` in its code, follows the IronNet Web API layout (Business/Features/<Plural>/Commands|Queries|Rules), or the user asks for IronNet features, endpoints, entities, permissions, caching, filtering, storage, payments, subscriptions and quotas, e-invoices, cargo, comments and attachments, AI and semantic search, locks, sagas, PDFs or other IronNet packages, or for the IronNet Client admin panel. Also for Turkish requests such as "IronNet'te feature/endpoint/entity ekle", "yetki/izin", "önbellek", "filtreleme", "dosya yükleme", "ödeme", "abonelik/kota", "e-fatura", "e-irsaliye", "kargo", "yorum/ek", "yapay zeka", "anlamsal arama", "yeni IronNet projesi", "neden 403 alıyorum".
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

- **New project:** follow `references/new-project.md`. A project is a renamed copy of the Web API
  template (`dotnet new ironnet-api` only when `IronNet.Templates` is installed). Its `.env` is made
  with `scripts/new-env.cs`, which generates the secrets and the administrator's password. If the user
  has IronNet Studio, its wizard does it.
- **In a project made from the IronNet Web API template**, read `references/template.md` first:
  auth, users, roles, sessions, API keys, audit, logs and backups already exist.
  `references/template-features.md` lists every request with its route, roles, permission and cache.
- **Admin panel (`<Name>.Client`, React):** read `references/client.md`; `references/client-pages.md`
  maps every screen to its route, permission and endpoints. After a backend feature, add its screen
  there only when the user asks.
- **The user works in IronNet Studio** (or asks about it, IronNet Database or IronNet Redis): read
  `references/studio.md` and `references/database-redis.md`, and point to the Studio tool that does
  the job (Generator, Migrations, Endpoints, Permission audit) instead of only writing code.
- **New feature or endpoint:** follow `references/conventions.md` and its checklist. A complete
  feature is in `examples/feature.md`; for uploads, per-user lists, background jobs, payments,
  e-invoices, plans and quotas, comments/attachments, AI and cargo start from the matching file in `examples/`.
- **Something fails at run time** (403 for everyone, 500 when anonymous, the app does not start, a list
  shows other users' rows, a key instead of a text): read `references/troubleshooting.md`.
- **Before using an IronNet API you have not used in this project**, read its reference, and for the
  exact interface and members `references/api/<Package>.md` (generated from the source; the index
  is `references/api/README.md`). Do not guess method names from other frameworks.
- **Before finishing**, check `references/pitfalls.md` for the packages you touched.
- **Build** with `dotnet build`. The IronNet analyzers (IRN001–IRN006) flag cache keys that name
  missing properties, `[Idempotent]` without `IIdempotentRequest`, and similar mistakes. Treat their
  warnings as errors.
- **Then run the checker** on the solution (also `/ironnet:check`):
  `dotnet run <this skill's folder>/scripts/ironnet-check.cs -- <solution folder>`. It finds what
  compiles but fails at run time: permissions without a seed row, `Translate` keys missing from a
  `lang/*.json`, per-user lists cached without `PerUser`, secret fields in `QueryFields`, lists without filter or sort, SaveChanges in
  handlers, writes in queries, commands without validator or cache removal, queries asking for a write
  permission, undocumented actions, entities without a migration, and in the Client missing texts,
  unseeded permissions and calls to missing controllers. Fix its errors; mention its warnings. The
  plugin's Stop hook runs it after a turn that changed the solution and returns errors in the changed
  files (`IRONNET_CHECK_HOOK=0` turns that off).
- **Upgrading IronNet:** `references/upgrade.md` lists what each version requires.

## References

| File | Read it for |
|---|---|
| `references/new-project.md` | Creating a project: Studio's wizard, or the same steps by hand |
| `references/blueprints.md` | Starting points for a whole system (e-commerce, marketplace, booking, SaaS, CRM…): entities, packages, open questions |
| `references/template.md` | What the Web API template already has: routes, roles, services, behaviors, Program.cs, .env |
| `references/client.md` | The IronNet Client: API calls, layout, permissions, texts, adding a screen |
| `references/conventions.md` | Project layout, naming, the files of a feature, the checklist |
| `references/pitfalls.md` | Mistakes that compile but fail at run time |
| `references/setup.md` | Package list, `Program.cs`, every configuration section and default, secret vaults (HashiCorp Vault, Azure Key Vault) |
| `references/pipeline.md` | Behavior order, attributes, input guards, API keys, validation messages, analyzers |
| `references/data.md` | Filtering/sorting, cursor paging, outbox, encryption, history, tenants, search, workflows, comments/attachments/activity feed, CSV/Excel, KVKK |
| `references/auth.md` | 2FA, sessions and devices, external logins, passkeys, impersonation |
| `references/messaging.md` | Background jobs, mail templates, notifications, SMS/push, webhooks, reports |
| `references/web.md` | Outgoing HTTP, ETags, API versions, OpenAPI, runtime settings, feature flags, telemetry |
| `references/files.md` | S3/Azure storage, upload checks, images, PDF documents and invoice PDFs |
| `references/turkiye.md` | TCKN/VKN/IBAN validators, NVİ (MERNİS) check, Money and TCMB rates, iyzico/PayTR/Stripe, plans/subscriptions/quotas (402), cargo (Yurtiçi/Aras/MNG/Sürat), e-Fatura/e-Arşiv with İzibiz/Uyumsoft/eLogo/Sovos, e-İrsaliye, e-SMM |
| `references/ai.md` | IronNet.AI: Claude/OpenAI/Ollama as `IChatClient`, `IAiAssistant` (ask, extract, classify, summarize, translate), semantic search and answers, vector stores |
| `references/testing.md` | `IronNetTestHost`: requests through the real pipeline with fakes |
| `references/testing-guide.md` | Setting up `{Ns}.Tests` and what to test in a feature |
| `references/troubleshooting.md` | Symptom → cause: 403/401/500, startup errors, IRN warnings, leaks, stale caches |
| `references/upgrade.md` | Steps and new language keys per IronNet version |
| `references/studio.md` | IronNet Studio: tool windows, Generator (and the shape it writes), Migrations, Endpoints, audits |
| `references/database-redis.md` | IronNet Database / Redis tools, the template's tables, every Redis key IronNet writes |
| `references/api/` | Generated: every public interface and `AddIronNet…`/`UseIronNet…` method per package |
| `references/template-features.md` | Generated: every request of the Web API template (route, roles, permission, cache) |
| `references/client-pages.md` | Generated: every Client screen (route, permission, endpoints it calls) |
| `references/deployment.md` | API on a VPS (systemd, Docker, Nginx, migrations) and the Client's `npm run deploy` |

| Example | Shows |
|---|---|
| `examples/feature.md` | A complete CRUD feature, every layer |
| `examples/upload.md` | File upload: limits, `IFormFile` → stream, `RelativePath`, download |
| `examples/per-user-list.md` | "My rows" lists: scope, `PerUser` cache, owner checks |
| `examples/background-job.md` | Jobs queued by commands, recurring jobs, idempotent handlers |
| `examples/payment.md` | Checkout, verified callback, refund (iyzico/PayTR/Stripe) |
| `examples/e-invoice.md` | e-Fatura/e-Arşiv from a paid order, gap-free numbers |
| `examples/plans-quotas.md` | Plan limits and features (402), live counts, the usage bar |
| `examples/comments-activity.md` | Comments with mentions, attachments and a history tab on an entity |
| `examples/ai.md` | Typed data from a mail with `IAiAssistant`, help pages searched and answered by meaning |
| `examples/cargo.md` | Shipping a paid order with a carrier and tracking it from a recurring job |

Commands (each loads this skill):
- Plan: `/ironnet:system <idea>` (questions, a plan for approval, then the whole system phase by phase; `continue` resumes).
- Build: `/ironnet:new-project <Name>`, `/ironnet:feature <Entity>`, `/ironnet:endpoint <Feature> <Operation>`,
  `/ironnet:permission <Plural.Action>`, `/ironnet:test <Feature>`, `/ironnet:migration <Name>`.
- Packages: `/ironnet:add-payments`, `/ironnet:add-billing`, `/ironnet:add-ai`, `/ironnet:add-cargo`,
  `/ironnet:add-einvoice`, `/ironnet:add-comments <Entity>`, `/ironnet:add-login`,
  `/ironnet:add-storage`, `/ironnet:add-notifications`, `/ironnet:add-report <Name>`.
- Generate: `/ironnet:from-database <connection>`, `/ironnet:from-spec <file>`, `/ironnet:relation <A> <B> <1-n|n-n>`,
  `/ironnet:enum <Name> <values>`, `/ironnet:role <Name> <permissions>`, `/ironnet:seed-data <Entity>`.
- Change: `/ironnet:add-field <Entity> <Name:type>`, `/ironnet:rename <Old> <New>`, `/ironnet:remove-feature <Feature>`,
  `/ironnet:translate`.
- Framework: `/ironnet:job`, `/ironnet:workflow <Entity>`, `/ironnet:import-export <Entity>`, `/ironnet:search <Entity>`,
  `/ironnet:mail-template <Name>`, `/ironnet:webhook <out|in>`, `/ironnet:multi-tenant`, `/ironnet:saga <Name>`,
  `/ironnet:setting <Name>`, `/ironnet:feature-flag <Name>`, `/ironnet:add-language <code>`.
- Client: `/ironnet:client-screen <Feature>`, `/ironnet:client-sync [API repo URL | folder]` (also for an API in another repository).
- Check: `/ironnet:check`, `/ironnet:why403 <route>`, `/ironnet:review`, `/ironnet:deploy-check`, `/ironnet:upgrade`,
  `/ironnet:security-audit`, `/ironnet:kvkk-audit`, `/ironnet:perf`, `/ironnet:api-diff [base]`, `/ironnet:explain-error`,
  `/ironnet:cleanup`, `/ironnet:test-gaps`, `/ironnet:load-test <route>`.
- Docs and infrastructure: `/ironnet:explain [feature]`, `/ironnet:http-file`, `/ironnet:docker`, `/ironnet:ci`, `/ironnet:er-diagram`,
  `/ironnet:docs`, `/ironnet:release-notes [base]`.
- IronNet maintainers: `/ironnet:sync-skill`.
