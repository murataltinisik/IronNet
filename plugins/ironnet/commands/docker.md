---
description: Adds a Dockerfile and docker-compose for an IronNet solution: the API, its database, Redis and RabbitMQ
argument-hint: "[services, e.g. postgres redis rabbitmq client]"
---

Containerize this IronNet solution, using the `ironnet` skill. Read `${CLAUDE_PLUGIN_ROOT}/skills/ironnet/references/deployment.md` (Docker) first.

1. Find what the solution uses: database provider, Redis, RabbitMQ, the Client, storage. `$ARGUMENTS` adds or limits.
2. `Dockerfile` for the API: multi-stage (SDK build, ASP.NET runtime), restore cached by copying the project files first,
   a non-root user, `ASPNETCORE_URLS`, a health check on the template's health endpoint, `.dockerignore` (bin, obj,
   `.env`, `node_modules`).
3. `docker-compose.yml`: the API, the database with a volume, Redis and RabbitMQ when used, the Client behind Nginx when
   asked; settings through `env_file: .env` (never secrets in the compose file); connection strings that use the
   service names. Migrations as a separate one-off service or command, not at every start, and say which.
4. Build the image (`docker build`) if Docker is available and report the result; otherwise say it was not built.
