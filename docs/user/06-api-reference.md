# API Reference

This reference describes the most important endpoints of the App Orchestrator API.
The complete, interactive documentation (Swagger UI) is at `/swagger` of the API, locally
`http://localhost:6241/swagger`.

**Route Prefix:** All endpoints are prefixed with `/api`
**Authentication:** All endpoints require a Bearer token of a member of the group `/Admin`:
`Authorization: Bearer <token>` (see [server-installation.md](07-server-installation.md#the-realm)).
**Operations:** Endpoints that change a stack queue an operation and answer `202 Accepted` with the
`OperationDTO`; see [Operations](#operations).

---

## Stacks

### `GET /api/stacks`

Lists all stacks, combining persisted database entries with live Docker status. Also includes Docker-discovered stacks with no database record (reported as `External` source).

**Response (200 OK):** `Array of StackDTO`

### `POST /api/stacks`

Deploys a new Registry Stack from a package in a connected App Registry.

**Request Body:** `application/json`

```json
{
  "stackName": "my-stack",
  "registryId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "packageId": "com.example.my-app",
  "version": "1.0.0",
  "envConfig": {
    "DATABASE_HOST": "db",
    "API_KEY": "secret"
  },
  "networkName": "gaeco-local"
}
```

**Response (202 Accepted):** `OperationDTO`

### `POST /api/stacks/custom`

Deploys a Custom Stack from compose content: `stackName`, `composeContent`, `envConfig`, `networkName`.

**Response (202 Accepted):** `OperationDTO`

### `GET /api/stacks/{projectName}`

Retrieves details for a specific stack by its Docker Compose project name.

**Response (200 OK):** `StackDetailsDTO`

### `PUT /api/stacks/{projectName}`

Partially updates a stack (display name, version update, values, environment). Only include the fields you want to change. A new `networkName` moves the stack and changes its id.

**Request Body:** `application/json`

```json
{
  "stackName": "new-name",
  "version": "1.1.0",
  "envConfig": {"API_KEY": "new-secret"},
  "networkName": "other-network"
}
```

**Response (202 Accepted):** `OperationDTO`

### `DELETE /api/stacks/{projectName}`

Stops the stack and removes all workspace files. Its backups are kept.

**Response (202 Accepted):** `OperationDTO`

### `DELETE /api/stacks/{projectName}/volumes`

Stops the stack and deletes its data volumes.

**Response (202 Accepted):** `OperationDTO`

### `POST /api/stacks/{projectName}/start`, `/stop`, `/restart`

Start the stack's existing containers as they are, stop them, or recreate them all.

**Response (202 Accepted):** `OperationDTO`

### `POST /api/stacks/{projectName}/rename` and `PUT /api/stacks/{projectName}/protection`

`{ "name": "…" }` gives the stack a new id; `{ "isProtected": true }` protects it from deletion. See
[stacks.md](01-stacks.md#name-and-id).

### `GET /api/stacks/{projectName}/containers`

The stack's containers with state, ports and image. `GET …/containers/{containerId}` for one,
`POST …/containers/{containerId}/start`, `/stop`, `/restart` to act on one, and
`GET …/containers/{containerId}/logs?since=&tail=&limit=` for its logs.

### `POST /api/stacks/{projectName}/credentials/renew`

Asks the lifecycle hooks for new credentials of the stack, then redeploys it. `StackDetailsDTO.canRenewCredentials` says whether a hook offers it; the platform registration offers none.

**Response (202 Accepted):** `OperationDTO`

### `POST /api/stacks/{projectName}/clone`

Creates a copy of the stack with a new name.

**Request Body:** `application/json`

```json
{
  "newStackName": "my-stack-copy",
  "networkName": "other-network"
}
```

**Response (201 Created):** `StackDTO`

### `GET /api/stacks/{projectName}/compose`

Returns the stack's compose content and values: `stackName`, `composeContent`, `envConfig`,
`secretsSet` (the names of its secrets).

### `PUT /api/stacks/{projectName}/compose`

Updates the compose file and values of a Custom Stack and redeploys it, after a backup.

**Request Body:** `{ "composeContent": "services: …", "envConfig": { … } }`

**Response (202 Accepted):** `OperationDTO`

### Values and secrets

A field with `secret: true` in the package's env schema (or `type: password`, the older spelling) is a **secret**. Secrets are stored encrypted and never returned: `GET /api/stacks/{projectName}` lists their names in `secretsSet` and leaves them out of `envConfig`. In an update, a secret left out of `envConfig` keeps its stored value; an empty value clears it.

A field the stack leaves unset runs with the default of the env schema.

Before every install and update the orchestrator checks that each required field of the env schema has a value – from the stack, a secret it already has, a shared variable of its environment, the schema's default, or a generated value (`generate`). Each non-empty value of the stack must also pass the checks of its field: its `type` (`number`, `boolean`, `url`, `hostname`, `select` with its `options`), `min`/`max`, `minLength`/`maxLength` and `pattern`. Shared variables and secrets the stack already has are not checked again, nor is a generated value it keeps. If a value is missing or invalid the request is refused with `400`, naming the fields and the problem (never the value), before anything changes.

### `POST /api/stacks/check-values`

Runs the same check without changing anything. Send `projectName` for a change to an existing stack, or `registryId`, `packageId` and `version` for a new one, plus `networkName` and `envConfig`.

**Response (200 OK):** `{ "complete": false, "missing": ["DB_PASSWORD"], "invalid": [{ "name": "APP_WORKER_COUNT", "problem": "must be at most 64" }] }`

### `GET /api/stacks/{projectName}/revisions`

Lists the revisions of the stack's values, newest first. Every install, update and change of values records one; the newest is in effect. Each entry names who made the change, why, and the package version in effect.

**Response (200 OK):** `StackRevisionDTO[]`

### `GET /api/stacks/{projectName}/operations?limit=50`

Lists the stored operations on this project name, newest first, including ones from before the last restart and of stacks that no longer exist.

**Response (200 OK):** `OperationDTO[]`

---

## Operations

Long-running work (deploy, update, delete, …) is queued as an operation. Endpoints that start one answer `202` with the operation; follow it with `GET /api/operations/{id}` or the event stream.

### `GET /api/operations?projectName=&activeOnly=`

The operations, optionally of one stack or only the running ones.

### `GET /api/operations/stream`

Operation state changes as Server-Sent Events, optionally for one `projectName` or `operationId`.
A browser `EventSource` cannot send a token: get a one-time ticket with
`POST /api/operations/stream-ticket` and pass it as `ticket`.

### `DELETE /api/operations/{id}`

Asks a running operation to stop, e.g. an image pull that never finishes. Answers `202`; the
operation reaches `Canceled` at its next cancellation point, and what Docker already did stays done.

### `GET /api/operations/{id}` and `GET /api/operations/{id}/log`

State and transcript of an operation. Finished operations are read from the stored history; the transcript is kept for operations that did not succeed.

### `POST /api/operations/{id}/release`

An operation that was queued or running when the orchestrator stopped is marked `Interrupted`, and its stack stays locked, also across restarts. Check the stack, then release it with this call. Releasing resets the deployments it left open: the lifecycle hooks hear that they failed (the platform host gets an abort).

**Response (200 OK):** `OperationDTO` · **409** when the operation is not interrupted or already released.

### `POST /api/operations/{id}/retry`

Releases an interrupted operation and redeploys the stacks it had started to deploy, in a new operation. The lifecycle hooks see the interrupted operation's id again, so the platform host reuses what it prepared.

**Response (202 Accepted):** `OperationDTO` of the new operation · **409** when the operation is not interrupted, already released, or left nothing to retry.

---

## Projects

Several stacks applied together from a blueprint; see [projects.md](05-projects.md).

### `POST /api/projects/{name}/plan`

Reckons a blueprint against what runs, without changing anything.

**Request Body:** `{ "blueprint": "<yaml>", "secrets": { "<stackName>": { "DB_PASSWORD": "…" } } }`

**Response (200 OK):** `BlueprintPlan` – per package `action` (`Install`, `Update`, `Unchanged`) and `problems`; `notInBlueprint`; `problems` of the whole blueprint. **400** when the YAML is not a valid blueprint.

### `POST /api/projects/{name}/runs`

Applies the blueprint as one transaction. Same body as the plan, plus `"prune": true` to remove stacks the blueprint no longer lists.

**Response (202 Accepted):** `OperationDTO` · **400** when the plan has problems, naming them · **409** when an operation runs on the project or one of its stacks.

### `GET /api/projects` and `GET /api/projects/{name}`

The projects with their environment, the stacks they own and the blueprint last applied.

**Response (200 OK):** `ProjectDTO[]` / `ProjectDTO`

### `GET /api/projects/{name}/blueprint`

The project as blueprint YAML, with the versions and values that run; without secrets.

### `GET /api/projects/{name}/runs` and `GET /api/projects/{name}/runs/{runId}`

The runs of a project, newest first, or one of them: `status` (`Running`, `Succeeded`, `RolledBack`, `RollbackFailed`), the blueprint, and per stack what was done.

**Response (200 OK):** `BlueprintRunDTO[]` / `BlueprintRunDTO`

---

## Networks

### `GET /api/networks`

Lists all managed networks.

**Response (200 OK):** `Array of NetworkDTO`

### `POST /api/networks`

Creates a new Docker network and persists it, with shared variables and version rules
(see [environments.md](02-environments.md)).

**Request Body:** `application/json`

```json
{
  "name": "my-network",
  "environmentVariables": [{"name": "DB_HOST", "value": "postgres", "isSecret": false}],
  "allowedVersionSuffixes": [],
  "allowPreReleases": true,
  "requireFixedImageTags": false,
  "allowDowngrade": true
}
```

**Response (201 Created):** `NetworkDTO`

### `GET /api/networks/{name}`

Retrieves details for a specific network.

**Response (200 OK):** `NetworkDTO`

### `PUT /api/networks/{name}`

Updates a network's shared variables and version rules.

**Response (200 OK):** `NetworkDTO`

### `POST /api/networks/{name}/redeploy-stacks`

Redeploys stacks of the environment; see [environments.md](02-environments.md#redeploying-after-a-change).

### `DELETE /api/networks/{name}`

Removes the network from the database and from Docker.

**Response (204 No Content)**

---

## Backups

See [backups.md](04-backups.md): `POST`/`GET /api/stacks/{projectName}/backups`,
`DELETE …/backups/{backupId}`, `…/restore`, `…/restore-as`, `…/export`; `POST /api/backups/import`;
`POST`/`GET /api/networks/{name}/backups`, `DELETE …/backups/{setId}`, `…/restore`, `…/export`;
`PUT /api/networks/{name}/backup-schedule`.

---

## App Registries

### `GET /api/app-registries`

Lists all connected App Registry instances.

**Response (200 OK):** `Array of AppRegistryDTO`

### `POST /api/app-registries`

Adds a new App Registry connection. `apiKey` is optional and stored encrypted.

**Request Body:** `application/json`

```json
{
  "name": "Main Registry",
  "baseUrl": "https://registry.example.com",
  "apiKey": null
}
```

**Response (201 Created):** `AppRegistryDTO`

### `GET`, `PUT`, `DELETE /api/app-registries/{id}`

Reads, updates or removes an App Registry connection.

### `GET /api/app-registries/{registryId}/applications`

The packages of a registry, read through the orchestrator: `…/applications/{packageId}`,
`…/versions`, `…/versions/{version}` and `…/versions/{version}/files/{fileName}`.

---

## Container Registries

### `GET /api/container-registries`

Lists all configured container image registries.

**Response (200 OK):** `Array of ContainerRegistryDTO`

### `POST /api/container-registries`

Adds a new container registry and runs `docker login`.

**Request Body:** `application/json`

```json
{
  "name": "My registry",
  "serverAddress": "registry.example.com",
  "username": "myuser",
  "password": "mypassword"
}
```

**Response (201 Created):** `ContainerRegistryDTO`

### `POST /api/container-registries/test`

Checks `serverAddress`, `username` and `password` with `docker login` without saving them.

**Response (200 OK):** `{ "success": true, "message": "…" }`

### `PUT /api/container-registries/{id}`

Updates a container registry entry and re-authenticates.

### `DELETE /api/container-registries/{id}`

Removes a container registry entry and runs `docker logout`.

---

## System

### `GET /api/system/warnings`

Problems of the host the orchestrator runs on, e.g. a Docker Engine older than the supported minimum.

---

## Common Status Codes

| Code                 | Meaning                                                             |
| :------------------- | :------------------------------------------------------------------ |
| **200 OK**           | Request successful.                                                 |
| **201 Created**      | Resource created successfully.                                      |
| **204 No Content**   | Resource deleted successfully.                                      |
| **400 Bad Request**  | Validation error. Check the error message in the response body.     |
| **401 Unauthorized** | Missing or invalid Bearer Token.                                    |
| **404 Not Found**    | The requested resource does not exist.                              |
| **202 Accepted**     | Operation queued; the body is the `OperationDTO`.                   |
| **409 Conflict**     | A resource with the same name/ID already exists, or an operation is running on the stack. |
| **502 Bad Gateway**  | An upstream service (Docker daemon, App Registry) is not reachable. |
