---
description: Turns the tables of an existing database into IronNet entities and features: configurations, CRUD, permissions, controllers
argument-hint: "<connection string name or provider> [tables; default: all]"
---

Build IronNet features from an existing database for `$ARGUMENTS`, using the `ironnet` skill.
Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/conventions.md` and `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/examples/feature.md` first.

1. Connection: take it from the user's `.env` / `appsettings` by name, or ask for one. Never write a connection string
   or password into a file or the answer. Read only: no change to the database.
2. Read the schema (`dotnet ef dbcontext scaffold ... --output-dir <temp folder> --no-onconfiguring` into a throwaway
   folder, or the provider's information schema): tables, columns, types, nullability, lengths, keys, foreign keys,
   unique indexes. Show the table list and ask which to bring in; skip migration history, logs and system tables.
3. Map each table to an IronNet entity: `Entity<Guid>` (or the key type the table really has; ask when keys are int and
   say what changes), base fields (Id, CreatedAt, UpdatedAt, DeletedAt, IsDeleted) only from the base class, real
   column and table names kept with `ToTable` / `HasColumnName` when they differ from the conventions, enums for
   code columns when the values are known, relations as navigation properties.
4. For each chosen table write the feature as `/ironnet:feature` does: configuration, DbSet, repository and DI, the
   standard commands and queries with validators from the column rules, rules for unique columns, `QueryFields`,
   controller, permissions with fixed-id seed rows, language keys in every `lang/*.json`.
5. Migrations: when the tables already exist, the first migration must not create them. Offer an empty baseline
   migration (`migrations add Baseline`, then empty its `Up`/`Down`) or `--ignore-changes`-style handling, and say why.
   Only IronNet's own tables (permissions, users…) may be created. `dotnet build` with no IRN warnings, then the checker (`dotnet run "${CLAUDE_PLUGIN_ROOT}/skills/ironnet/scripts/ironnet-check.cs" -- "<solution folder>"`, as in `/ironnet:check`). Fix what they report.
