# Architecture

The App Orchestrator is a .NET 10 API and a React client. The API controls the Docker daemon of the
host it runs on: it writes a workspace per stack to disk, runs `docker compose` for it and keeps what
it manages in PostgreSQL. The client is a standalone web app and also a Module Federation remote for
the gaeco PluginHost.

```
Browser ──▶ Client (React, nginx) ──▶ API (ASP.NET Core) ──▶ Docker daemon (socket): docker compose, Docker.DotNet
                 │                         ├──▶ PostgreSQL (stacks, environments, registries, revisions, operations, projects)
                 └──▶ Keycloak (OIDC)      ├──▶ App registries (packages, compose files, env schemas, package files)
                                           └──▶ Platform host of an environment (optional modules)
```

## Parts

| Path | What |
| --- | --- |
| `Server/Api` | Endpoints (FastEndpoints, one class per endpoint, grouped by feature under `Endpoints/`), services (`Services/Docker`, `Stacks`, `Operations`, `Backups`, `Blueprints`, `RegistryApi`, `Storage`), options, startup |
| `Server/Domain` | Entities and repository interfaces, no framework dependencies |
| `Server/Infrastructure` | `AppOrchestratorDbContext`, EF Core migrations, repositories |
| `Server/Abstractions` | The extension points the modules plug into: `IStackLifecycleHook` (before and after every deployment, on delete) and `IEnvironmentLifecycleHook` with environment notices |
| `Server/Module.Mfe` | Sends the platform host a snapshot of the MFE containers and `app.*` labels of an environment (`Modules:Mfe`) |
| `Server/Module.Platform` | Registers each deployment with the platform host of its environment (`Modules:PlatformRegistration`) |
| `Client` | React 19, TypeScript, Vite, Material UI, React Query; exposes `./App` for the PluginHost |

## Operations

Everything that changes Docker (deploy, update, start, stop, restart, rename, delete, backup,
restore, project runs) is an **operation**. The endpoint queues it and answers `202` with the
operation; a worker runs it. One operation at a time holds a stack; another request for the same
stack gets `409`. Operations are stored (`OperationRecord`, kept `Orchestrator:OperationHistoryRetention`,
90 days) with their log; the client follows them over Server-Sent Events
(`GET /api/operations/stream`, opened with a one-time ticket). An operation that was running when the
orchestrator stopped is marked `Interrupted` and its stack stays locked until it is released or
retried.

Docker Compose runs as a CLI subprocess (`docker compose -p <project> … up -d`), with
`Orchestrator:ComposeCommandTimeout` (10 min); live status, containers, logs and networks come from
the Docker Engine API through Docker.DotNet. `StackStateEventListener` follows Docker events to
report the settled state of a stack.

## Deployments and the platform host

A deployment resolves the compose file and the values of the stack, checks them against the env
schema and the environment's version rules, writes the workspace and runs compose. Around it the
lifecycle hooks run in one transaction: `PlatformRegistrationHook` sends the stack's `app.*` labels
and package files to the platform host (the container labelled `orchestrator.platform=true` in the
environment's network, authenticated with its label `orchestrator.platform.key`) before the
containers start, passes the variables the host returns through the process environment only, and
commits or aborts afterwards. Open deployments are stored (`OpenDeployment`) so an interrupted one
can be aborted or retried. `MfeStackLifecycleHook` and `MfeDockerEventListener` send the host a
snapshot of the environment after every deployment and container start or stop. Details:
[Stacks: platform registration](../user/01-stacks.md#platform-registration).

Mounting the Docker socket gives the container full control over the host's Docker daemon: only
trusted administrators may reach the orchestrator.

## Client

| Path | What |
| --- | --- |
| `src/api/orchestrator` | The API client, generated from the Swagger definition (`npm run fetch-api`) |
| `src/pages` | Stacks, stack details, deploy, App Store, project deploy, environments, app and container registries |
| `src/features` | Feature modules: stacks, networks, app and container registries, store, project deploy, operations, system warnings |
| `src/layout`, `src/theme` | Navigation, Material UI theme |
| `src/App.tsx`, `src/StandaloneApp.tsx` | The module exposed to the PluginHost, and the standalone app with its own OIDC login |

The App Store reads app registries through the API (`/api/app-registries/{id}/applications/…`),
never directly.
