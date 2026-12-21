# Creating a new IronNet project

A project is a copy of a template repository with the template's name, `TestAPI`, replaced by the
project's name (by hand, or with `dotnet new` from the `IronNet.Templates` package):

| Template | Repository | Default branch |
|---|---|---|
| Web API | `murataltinisik/IronNet.TestAPI` | `master` |
| IronNet Client (React admin panel) | `murataltinisik/IronNet.Client` | `main` |

Both repositories are public and MIT-licensed: cloning needs no GitHub sign-in. If the clone fails
(no network), say so instead of writing the project from memory. IronNet Studio ships the same templates (`builtin:ironnet-webapi`,
`builtin:ironnet-client`).

## With IronNet Studio (recommended for people)

New solution → "IronNet Web API" runs a wizard:

1. **Project:** solution name, project name (a C# namespace such as `Acme.Shop`), folder, target
   framework, where IronNet comes from (the framework's source folder or NuGet), HTTP/HTTPS ports.
   Optionally an IronNet Client (React admin panel) next to it.
2. **Services:** Redis and SQL Server in Docker. Studio creates or starts the containers and waits
   until they answer.
3. **Settings:** the `.env` rows from the template's `.env.example`. Studio generates the secrets
   and tests both connection strings.
4. **Create and build:** the files are written, then `dotnet build`.
5. **Database:** `dotnet ef migrations add InitialCreate` + `database update`, then
   `dotnet run -- --seed` for the first administrator.
6. **Docker (optional):** an image for the API.

When the user has Studio, point them to this wizard instead of doing it by hand.

## By hand (what the wizard does)

With the `IronNet.Templates` package installed (`dotnet new install IronNet.Templates`; check with
`dotnet new list ironnet`), `dotnet new ironnet-api -n <SolutionName>` does steps 1 and 2 in one go
(`dotnet new ironnet-client -n <SolutionName>.Client` for the panel). Otherwise:

1. **Get the template** into an empty folder `<parent>/<SolutionName>`, without its history:
   ```bash
   git clone --depth 1 https://github.com/murataltinisik/IronNet.TestAPI.git <SolutionName>
   rm -rf <SolutionName>/.git
   ```
2. **Rename:** replace `TestAPI` with the project name in every folder name, file name and text
   file (`.cs`, `.csproj`, `.sln`, `.json`, `.txt`…), so `TestAPI.Business` becomes
   `Acme.Shop.Business` and `namespace TestAPI.Entity` becomes `namespace Acme.Shop.Entity`.
   Copy binary files unchanged. Rename `_gitignore` to `.gitignore` if the copy has one, then rename
   the solution file to `<SolutionName>.sln`.
3. **`.gitignore`:** make sure it contains `.env`.
   **Personal values:** the template keeps them empty (`ExceptionHandling:AlertRecipientEmail`, every
   value under `Mail`); still search the copy for `@` and real host names before the first commit. The
   new project's own values go into its `.env`.
4. **IronNet references:** the projects use the IronNet packages from nuget.org
   (`<PackageReference Include="IronNet.X" Version="1.0.0" />`). Keep them, all on the same version.
   To work against a local build of the framework instead (IronNet maintainers), replace them with
   `<ProjectReference>`s to the framework's projects. An older copy of the template may still have
   `<Reference Include="IronNet.X"><HintPath>…\bin\Debug\…</HintPath></Reference>`: turn each into
   the PackageReference above, and raise the `Microsoft.Extensions.*` references to at least the
   version the IronNet packages need (restore fails with NU1605 otherwise).
5. **Layering:** API → Business, Infrastructure; Business → Entity; Infrastructure → Business,
   Entity; Entity → nothing. Keep only these project references between the four.
6. **`.env`** in the API folder: always with the skill's script, never by copying the example and
   leaving it (the API does not start with an empty `Jwt__Secret` or `Encryption__Key`):
   ```bash
   dotnet run <skill>/scripts/new-env.cs -- <Name> --database <Name> [--sql "<connection>"] [--redis "<connection>"] [--admin-email <address>]
   ```
   It copies `.env.example` (comments and order kept), fills `Encryption__Key` and `Jwt__Secret` with
   32 random bytes, generates a 20-character `Seed__Admin__Password` (printed once: tell the user) and
   sets the database name; values already in `.env` are kept, so running it again is safe. It leaves
   `Recaptcha__SecretKey` and `Mail__*` empty: those come from Google and the user's SMTP, a random
   value there fails later. Then:
   - `ConnectionStrings__SqlServer`, `ConnectionStrings__RedisServer`: the user's real servers (ask;
     never invent a password). Test them.
   - `IronNet__Services__Mail__*`: the user's SMTP. Leave them empty if unknown.
   Never commit this file or write its values into `appsettings.json`.
7. **Ports:** set `applicationUrl` in the API's `Properties/launchSettings.json` when several APIs
   run on one machine.
8. **Build:** `dotnet build <SolutionName>.sln`.
9. **Database**, from the API folder (Program.cs reads `.env` from the working directory):
   ```bash
   dotnet tool install --global dotnet-ef   # once, same major version as EF Core
   dotnet ef migrations add InitialCreate --project ../<Name>.Infrastructure --startup-project . --context ApplicationDbContext
   dotnet ef database update --project ../<Name>.Infrastructure --startup-project .
   dotnet run --no-build -- --seed          # first administrator from Seed__Admin__*
   ```
   Roles and permissions come with the migration. The administrator is created by the API itself
   (`AdminSeeder`), because only it hashes the password the way login checks it. Do not insert
   users with SQL.
10. **Run:** `dotnet run` and open `/scalar` in development to see the API.

## The IronNet Client (optional)

The admin panel for the API, inside the solution folder as `<Name>.Client` (Studio looks for it
there). How it works inside: `client.md`.

1. `git clone --depth 1 https://github.com/murataltinisik/IronNet.Client.git <Name>.Client`, then
   `rm -rf <Name>.Client/.git`.
2. Replace `TestAPI` with the project name in every text file (titles, README,
   `deploy/deploy.env.example`).
3. `.env` in the client folder: `VITE_API_URL=http://localhost:<api http port>`. Vite forwards `/api`
   to it in development. The `.gitignore` already excludes `.env` and `deploy/deploy.env`.
4. `npm install`, then `npm run dev`. `npm run build` must pass. `npm run deploy` publishes to a VPS
   behind Nginx (settings in `deploy/deploy.env`, from `deploy.env.example`).

A Client in its own repository, for an API that already exists elsewhere: do steps 1–4 in a new folder (name
`<Name>.Client`), then `/ironnet:client-sync <API GitHub URL or folder>` writes the screens for the API's own
features and records the source in `.ironnet/backend.json`.

## Putting the new project on GitHub

Offer it when the project builds; do it only after the user says yes, and ask for the repository
name (default: the solution name). Create it **private** unless the user asks for public.

```bash
git init -b main
git add -A
git diff --cached --name-only | grep -E '(^|/)(\.env|deploy\.env)$' && echo "STOP: a secrets file is staged"
git commit -m "Create <SolutionName> from the IronNet templates"
gh repo create <name> --private --source . --push
```

Before the commit, `.env` and `deploy/deploy.env` must not be staged and no personal value from
the template may remain. Commit under the user's own git identity.

## Checks after creating

- No `TestAPI` left anywhere: search the new folder for it.
- No e-mail address or SMTP host from the template in `appsettings.json`.
- `dotnet build` with no errors and no IRN warnings.
- `GET /health` is healthy (SQL Server and Redis).
- Logging in with the seeded administrator returns an access token.
