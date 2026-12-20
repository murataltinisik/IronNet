# Deploying an IronNet project

The usual setup on one VPS: the API runs as a service on `127.0.0.1:8080`, Nginx serves the Client
and passes `/api/` to the API on the same domain (no CORS, the token stays on that domain). SQL
Server and Redis run on the server or as managed services.

Ask before running anything against a server; never put server addresses, passwords or keys in
the repository.

## The API

### Settings on the server

- Secrets come from environment variables, never `appsettings.json`: the same names as `.env`
  (`ConnectionStrings__SqlServer`, `ConnectionStrings__RedisServer`, `IronNet__Services__Jwt__Secret`,
  `IronNet__Services__Encryption__Key`, `Seed__Admin__*`…). The template's `Program.cs` loads `.env`
  from the **current directory**, so either run the service from the folder holding `.env` or set
  the variables in the service definition.
- `ASPNETCORE_ENVIRONMENT=Production`: OpenAPI and Scalar are mapped only in Development, and
  `UseIronNetForceHttps` runs outside Development.
- **Behind Nginx**, the proxy must be trusted, or every client has the proxy's IP (rate limits, brute
  force protection and the IP blacklist then hit everyone at once) and HTTPS is not recognised.
  The template trusts loopback (`IronNet:Services:Proxy:KnownProxies: ["127.0.0.1", "::1"]`); add
  the proxy's address when it runs elsewhere (another container, a load balancer). Nginx must send
  `X-Forwarded-For` and `X-Forwarded-Proto` (the Client's `deploy/nginx.conf` does).
- Settings are validated at startup: a missing or short secret stops the service with the list of
  problems in its log (`journalctl -u <service>`).

### Database

Apply migrations before the new version starts:

```bash
dotnet ef database update -p {Ns}.Infrastructure -s {Ns}            # from a machine that reaches the database
# or a self-contained bundle copied to the server:
dotnet ef migrations bundle -p {Ns}.Infrastructure -s {Ns} -o efbundle --self-contained -r linux-x64
./efbundle --connection "$ConnectionStrings__SqlServer"
```

Read the migration first: `DropTable`, `DropColumn` and `AlterColumn` lose data. The first
administrator is created at startup from `Seed__Admin__*`; `dotnet {Ns}.dll --seed` seeds and exits.

### Publish and run with systemd

```bash
dotnet publish {Ns}/{Ns}.csproj -c Release -o publish
# copy publish/ to /opt/{ns}/ (rsync or scp), then on the server:
```

```ini
# /etc/systemd/system/{ns}.service
[Unit]
Description={Ns} API
After=network.target

[Service]
WorkingDirectory=/opt/{ns}
ExecStart=/usr/bin/dotnet /opt/{ns}/{Ns}.dll
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=ASPNETCORE_URLS=http://127.0.0.1:8080
EnvironmentFile=/opt/{ns}/.env
Restart=always
User=www-data

[Install]
WantedBy=multi-user.target
```

`sudo systemctl daemon-reload && sudo systemctl enable --now {ns}`. The `.env` there is readable
only by the service user (`chmod 600`). Storage (`IronNet:Services:Storage:RootPath`, the template's
`./Storage`) and `wwwroot` must be writable by that user and kept between deployments.
`/health` reports SQL Server and Redis; use it after a restart.

### Docker

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish {Ns}/{Ns}.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "{Ns}.dll"]
```

Pass the secrets with `--env-file .env` (never `COPY` the `.env` into the image), mount the storage
folder as a volume, and add the Docker network's gateway to `KnownProxies` when Nginx runs on the
host. Projects that reference IronNet through local DLL paths (not NuGet) must have them inside the
build context.

## The Client (`{Ns}.Client`)

```bash
cp deploy/deploy.env.example deploy/deploy.env    # host, domain, folder, API upstream, HTTPS
npm run deploy
```

It builds, uploads `dist/` over SSH, installs the Nginx site from `deploy/nginx.conf` (static files,
`/api/` → `DEPLOY_API_UPSTREAM`) and with `DEPLOY_HTTPS=yes` gets a Let's Encrypt certificate. The
server needs Nginx (and certbot for HTTPS), the domain's DNS record and an SSH user that may `sudo`.
`deploy/deploy.env` is not committed. Run it again to publish a new version. Details in `client.md`.

## Checklist before going live

- `.env` / `deploy.env` not in git (`git diff --cached --name-only` shows neither).
- Production JWT and encryption keys generated for this server, not copied from development.
- Migrations reviewed and applied; administrator password changed after the first sign-in.
- `KnownProxies` matches the real proxy; HTTPS works and HTTP redirects.
- CORS: the template allows all origins (`AllowAll`). With the Client on the same domain, limit it
  to the domains that really call the API.
- Backups of the database and the storage folder (the template's `Backups` endpoint makes one zip).
