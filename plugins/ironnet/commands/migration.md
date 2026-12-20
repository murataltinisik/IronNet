---
description: Creates an EF Core migration for an IronNet solution and flags operations that can lose data before it is applied
argument-hint: "<MigrationName> [apply]"
---

Create the migration `$ARGUMENTS` for this IronNet solution, using the `ironnet` skill.

1. Find the projects: migrations in `{Ns}.Infrastructure`, startup project `{Ns}` (the API). Check that `dotnet ef` is
   installed (`dotnet tool list -g`; otherwise offer `dotnet tool install -g dotnet-ef`) and that the solution builds.
2. Run `dotnet ef migrations add <Name> -p {Ns}.Infrastructure -s {Ns}`. The name is PascalCase and says what changes
   (`AddOrderComments`, `AddProductsPermissions`).
3. Read the generated migration and report:
   - risky operations: `DropTable`, `DropColumn`, `AlterColumn` that narrows a type or makes a column required,
     `RenameColumn` / `RenameTable` that EF wrote as drop + add (data loss): name each one and suggest the fix (a rename,
     a default value, a data step);
   - seed changes: deleted or re-inserted rows mean a seed id changed; existing ids must never change;
   - an empty migration: the model did not change (a missing `DbSet` or `Apply…()` call in `OnModelCreating`).
4. Apply it (`dotnet ef database update -p {Ns}.Infrastructure -s {Ns}`) only when `apply` is in the arguments or the user
   agrees, and never against a production database without asking twice. If the risky report is not empty, ask
   before applying even when `apply` was given.
