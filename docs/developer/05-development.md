# Development

## Local stack

Prerequisites: Docker Desktop (or Docker Engine 25+ with the Compose plugin), .NET 10 SDK, Node.js 26.

From `_docker/`:

```bash
cp .env.example .env
docker compose -f docker-compose.yml -f docker-compose.override.yml up -d --build
```

| Service | Address |
| --- | --- |
| UI | http://localhost:3000 |
| API, Swagger UI | http://localhost:6241/swagger |
| PostgreSQL | `localhost:6433` |

The override builds both images from source, publishes the ports on `127.0.0.1`, switches
authentication off (`Auth__Enabled=false`, `VITE_AUTH_DISABLED=true`: every request runs as a local
admin) and puts the client into the network `gaeco-local` (`ENVIRONMENT_NETWORK`), which must exist:
start it next to the gaeco platform, or create it with `docker network create gaeco-local`. The
client carries `app.client=app-orchestrator` and the `app.mfe.*` labels, so the PluginHost shows it.
Set `IMAGE_BASE_PATH` in `.env` to the registry you pull from when you start without `--build`.

## Without Docker

API, from `Server/Api/` (launch profile on http://localhost:6241, `appsettings.Development.json`):

```bash
dotnet run
```

It needs the PostgreSQL of the local stack (`localhost:6433`) and talks to Docker Desktop through
`npipe://./pipe/docker_engine` (`Orchestrator:DockerHostUri`; on Linux `unix:///var/run/docker.sock`).
Authentication is on unless `Auth__Enabled=false` is set; while it is on, Keycloak at `Keycloak:Host`
must have the public client `Keycloak:ClientId` (see
[Keycloak clients per app](https://github.com/gaeco-ekkodale/gaeco/blob/main/docs/developer/keycloak/own-keycloak-client.md)).
Migrations are applied at start.

Client, from `Client/`:

```bash
npm install
npm run dev          # http://localhost:3000
npm run lint
npm run build
npm run fetch-api    # regenerates src/api/orchestrator from the running API's Swagger definition
```

## Tests

```bash
dotnet test Gaeco.AppOrchestrator.sln
```

`Server/Api.Tests` and `Server/Infrastructure.Tests`.

## Migrations

EF Core 10 with PostgreSQL 18; the API applies pending migrations at start. Run from the repository
root with dotnet-ef 10.0.x (the .NET 10 SDK runs it without installing anything):

```powershell
# Add one (PascalCase name); commit it with its .Designer.cs and the updated model snapshot
dotnet dnx dotnet-ef@10.0.12 --yes -- migrations add AddSomething `
  --project ./Server/Infrastructure/Infrastructure.csproj `
  --startup-project ./Server/Api/Api.csproj

# Fails if the model has changes no migration covers yet
dotnet dnx dotnet-ef@10.0.12 --yes -- migrations has-pending-model-changes `
  --project ./Server/Infrastructure/Infrastructure.csproj --startup-project ./Server/Api/Api.csproj
```
