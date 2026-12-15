# Interfaces

The orchestrator has no Kafka topics, no SignalR hubs and no Contracts or Projection packages.

## REST API

The API (FastEndpoints) is described in the [API reference](../user/06-api-reference.md); the Swagger UI
is at `/swagger`. Requests are validated with FluentValidation before the endpoint runs. All endpoints
require the policy `AdminOnly`: a JWT from Keycloak with `/Admin` in the claim `groups`. With
`Auth:Enabled=false` (local development only) every request runs as a local admin.

Operations answer `202` with the operation, or `409` while another operation holds the stack; the
client follows them over Server-Sent Events (`GET /api/operations/stream`, opened with a one-time
ticket). See [Architecture: operations](01-architecture.md#operations).

## Platform host

Per environment the orchestrator finds the platform host by its label `orchestrator.platform=true`
and sends the key of its label `orchestrator.platform.key` as header `X-Platform-Key`:

- `Module.Platform` registers every deployment: the stack's `app.*` labels and package files before
  the containers start, then commit or abort
  ([Stacks: platform registration](../user/01-stacks.md#platform-registration)).
- `Module.Mfe` sends a snapshot of the MFE containers and `app.*` labels to `Modules:Mfe:HostSyncPath`
  (`/api/snapshot`) after every deployment and container start or stop.

## App registries

The API reads packages, compose files, env schemas and package files from the app registries
(`Services/RegistryApi`, a client generated from the registry's API). The client reaches them only
through the orchestrator (`/api/app-registries/{id}/applications/…`).

## PluginHost

The client exposes `./App` as a Module Federation remote; the container carries
`app.client=app-orchestrator` and the `app.mfe.*` labels ([Configuration](04-configuration.md)).
