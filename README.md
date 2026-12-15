<div align="center">
  <img src="https://raw.githubusercontent.com/gaeco-ekkodale/.github/main/assets/gaeco_logo_horizontal_color.png" width="200" alt="gaeco logo">

  # core-app-orchestrator

  <em>Deploys and manages the Docker Compose based application stacks, shared networks and container registries of a gaeco installation.</em>

  [![License](https://img.shields.io/badge/license-fair--code-blue.svg)](LICENSE.md)
  [![Version](https://img.shields.io/github/v/release/gaeco-ekkodale/core-app-orchestrator)](../../releases)

  [gaeco-ekkodale Organization](https://github.com/gaeco-ekkodale) · [All Repos](https://github.com/orgs/gaeco-ekkodale/repositories)
</div>

---

gaeco (Graphs for Architecture, Engineering, Construction, Operations) is an event-driven microservice platform for BIM data management. It translates external building-industry standards (IFC, IBPDI, Brick Schema, ASHRAE 223 and others) into a shared, versioned classification and relationship model (Guideline + Ontology) and exposes consistent, graph-based building data (Instance) across use cases and departments — without forcing every consumer onto one rigid schema. Built for organizations managing building/portfolio data across disconnected departmental systems (construction, facilities management, leasing, accounting) that need automatic, reliable data propagation instead of manual, error-prone hand-offs.

> This project is licensed under the [Source Available](LICENSE.md). Source code is viewable and usable; commercial use is restricted.

---

# App Orchestrator

Installs and runs applications on a Docker host for people who do not want to work with Docker.
It deploys packages from an app registry (or a compose file of your own) as stacks, groups them into
environments with shared settings and version rules, backs them up and restores them, moves them
between environments and instances, and applies whole projects from a blueprint. On a gaeco platform
it is the deployment plane: it registers every app it deploys with the platform and tells the
[PluginHost](https://github.com/gaeco-ekkodale/PluginHost) which micro-frontends to load.

A .NET 10 API (FastEndpoints, EF Core, PostgreSQL) controls the host's Docker daemon; a React client
(standalone, or inside the PluginHost) is its UI. People sign in through Keycloak.

It runs as part of the gaeco platform (see the [quick start](https://github.com/gaeco-ekkodale/gaeco),
UI at http://localhost:3000), or on its own server with its own Keycloak
([server installation](docs/user/07-server-installation.md)).

## Develop locally

```bash
cd _docker
cp .env.example .env
docker compose -f docker-compose.yml -f docker-compose.override.yml up -d --build
```

UI http://localhost:3000, API http://localhost:6241/swagger, PostgreSQL `localhost:6433`;
authentication is off locally. Tests: `dotnet test Gaeco.AppOrchestrator.sln`; client: `npm run dev`,
`npm run lint`, `npm run build` in `Client/`. Details in [docs/developer/05-development.md](docs/developer/05-development.md).

| Path | What |
| --- | --- |
| `Server/Api`, `Server/Domain`, `Server/Infrastructure` | the API, entities, database |
| `Server/Abstractions`, `Server/Module.Mfe`, `Server/Module.Platform` | lifecycle hooks and the modules for the platform host |
| `Client/` | the React client |
| `_docker/` | local (`docker-compose.yml` + override) and server (`docker-compose.server.yml`) setup, Keycloak realm |
| `build/`, `_pipeline/` | NUKE build on the shared package `Gaeco.Pipelines.Build`, Azure Pipelines |

## Documentation

- [docs/user/](docs/user/README.md): the user guide: stacks, environments, registries, backups,
  projects, API reference, server installation
- [docs/developer/](docs/developer/README.md): architecture, interfaces, data model, configuration,
  development (local setup, tests, migrations)
