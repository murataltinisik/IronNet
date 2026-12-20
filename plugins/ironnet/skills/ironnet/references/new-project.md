# Creating a new IronNet project

There is no `dotnet new` template. A project is a copy of the IronNet Web API template (the
IronNet.TestAPI repository, or IronNet Studio's built-in `ironnet-webapi` template) with the
template's name, `TestAPI`, replaced.

## With IronNet Studio (recommended for people)

New solution → "IronNet Web API" runs a wizard:

1. **Project:** solution name, project name (a C# namespace such as `Acme.Shop`), folder, target
   framework, where IronNet comes from (the framework's source folder or NuGet), HTTP/HTTPS ports.
   Optionally an IronNet Client (React admin panel) next to it.
2. **Services:** Redis and SQL Server in Docker. Studio creates or starts the containers and waits
   until they answer.
3. **Settings:** the `.env` rows from the template's `env.example.txt`. Studio generates the secrets
   and tests both connection strings.
4. **Create and build:** the files are written, then `dotnet build`.
5. **Database:** `dotnet ef migrations add InitialCreate` + `database update`, then
   `dotnet run -- --seed` for the first administrator.
6. **Docker (optional):** an image for the API.

When the user has Studio, point them to this wizard instead of doing it by hand.

## By hand (what the wizard does)

1. **Copy** the template's solution folder to `<parent>/<SolutionName>`. The target must be empty.
2. **Rename:** replace `TestAPI` with the project name in every folder name, file name and text
   file (`.cs`, `.csproj`, `.sln`, `.json`, `.txt`…), so `TestAPI.Business` becomes
   `Acme.Shop.Business` and `namespace TestAPI.Entity` becomes `namespace Acme.Shop.Entity`.
   Copy binary files unchanged. Rename `_gitignore` to `.gitignore` if the copy has one, then rename
   the solution file to `<SolutionName>.sln`.
3. **`.gitignore`:** make sure it contains `.env`.
4. **IronNet references:** the template references the framework's built DLLs through
   `<Reference Include="IronNet.X"><HintPath>..\..\IronNet\…\bin\Debug\net10.0\IronNet.X.dll</HintPath></Reference>`.
   Either point those HintPaths at the framework folder on this machine and build it
   (`dotnet build -c Debug IronNet.sln` there), or replace each with
   `<PackageReference Include="IronNet.X" Version="…" />` when the packages are on a feed.
   Remove `<Reference>`s whose HintPath points into a machine's `dotnet` folder.
5. **Layering:** API → Business, Infrastructure; Business → Entity; Infrastructure → Business,
   Entity; Entity → nothing. Keep only these project references between the four.
6. **`.env`** in the API folder, from `env.example.txt`:
   - `ConnectionStrings__SqlServer`, `ConnectionStrings__RedisServer`: real servers. Test them.
   - Keys ending in `Key` or `Secret`, except mail keys (`Jwt__Secret`, `Encryption__Key`,
     `Recaptcha__SecretKey`): random strong values, at least 32 characters.
   - `Seed__Admin__*`: the first administrator. Generate a password of at least 16 characters if
     none is given, and tell the user what it is.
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

## Checks after creating

- No `TestAPI` left anywhere: search the new folder for it.
- `dotnet build` with no errors and no IRN warnings.
- `GET /health` is healthy (SQL Server and Redis).
- Logging in with the seeded administrator returns an access token.
