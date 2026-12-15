# Managing Stacks

A **Stack** is a Docker Compose project managed by the App Orchestrator. There are two types of stacks:

- **Registry Stack**: Deployed from a versioned package in a connected App Registry. Version updates are managed via the Orchestrator UI.
- **Custom Stack**: Deployed from a user-supplied `docker-compose.yml`. The compose file can be edited directly.

## Viewing Stacks

Open **Stacks** in the navigation bar. The list shows all managed stacks together with their live Docker status (e.g., Running, Stopped, Partial).

Stacks discovered in Docker that have no database record are also shown, labeled as **External**.

## Deploying a Stack from the App Store

1. Open **App Store** in the navigation bar.
2. Browse available packages from the connected App Registries.
3. Click on a package version and select **Deploy**.
4. Fill in the environment configuration form built from the `.env.schema.yaml`: fields without a group first, then one section per group. Each field gets the control of its type (dropdown, switch, number field) and shows a problem with its value right at the field; **Deploy** stays disabled until every required value is set and every value is valid. Advanced fields and groups, and the variable names, are only shown in the expert view (the `{}` button next to *Configuration*); hidden fields keep their default or generated value.
5. Optionally assign the stack to a **Network** (Environment).
6. Click **Deploy** to start the stack.

Alternatively, use **Stacks → Deploy**, choose **From app registry** and provide the registry, package id, version and values.

## Deploying a Custom Stack

Use **Stacks → Deploy → Custom (docker-compose)**, or `POST /api/stacks/custom` with `stackName`, `composeContent`, `envConfig` and `networkName`.

## Stack Lifecycle

From the stack detail page (`/stacks/:id`) you can perform the following operations:

| Action             | Description                                                                            |
| :----------------- | :------------------------------------------------------------------------------------- |
| **Start**          | Starts the stack's containers as they are (`docker compose up -d --no-recreate`).      |
| **Stop**           | Stops all containers in the stack; they are kept.                                      |
| **Restart**        | Recreates all containers of the stack (`--force-recreate`), a deployment like an update. |
| **Update version** | _(Registry Stacks only)_ Fetches the new compose file from the registry and redeploys. |
| **Edit compose**   | _(Custom Stacks only)_ Edit the `docker-compose.yml` content directly in the UI.       |
| **Clone**          | Creates a copy of the stack with a new name.                                           |
| **Delete volumes** | Stops the stack and deletes its data volumes (not for a protected stack).            |
| **Delete**         | Stops the stack and removes all workspace files. Its backups are kept.                 |

## Platform registration

With the module `Modules:PlatformRegistration` on, a deployment is a transaction with the platform host of the stack's environment, the container with the label `orchestrator.platform=true` in its network. Every call sends the value of its label `orchestrator.platform.key` as header `X-Platform-Key`. A host without that label is not called; the operation says so and the environment shows a notice, as it does when the host refuses the key (401).

1. Before every `docker compose up` of an install, update, redeploy, restart, rename, restore or blueprint run, the orchestrator resolves the compose file and sends every `app.*` label of each service, with the package id and the operation id, to the platform host (`PUT /api/apps/{packageId}/deployments/{operationId}`), as `multipart/form-data`: the field `request` (without file name) holds `{ "stack": …, "services": { "<service>": { "<label>": "<value>" } } }`. With them go the package files below the folder `Modules:PlatformHost:FilesFolder` (default `gaeco`), each as a field with a file name, its field name the path below that folder, percent-encoded (`sub%2Fx.guideline`); the files are streamed from disk, none is read into memory. The calls to the platform host may take up to 30 minutes, since the host checks and uploads the files on the way. The package declares these files under `packageFiles` in its manifest; the orchestrator unpacks them into `package_files/` of the workspace. Stacks without a package, without `app.*` labels and files, or holding the platform host itself are left out.
2. The host may answer with variables per service. The orchestrator writes `docker-compose.hooks.yml` into the workspace, which only holds references such as `${ORCHESTRATOR_HOOK_1}`, and passes the values in the process environment of `docker compose`. They are never stored in the database, a file or a log. The gaeco PlatformConfig Server returns none: a package brings the client id and secret of its services itself (the secret as a generated field, also in the label `app.client.secret`).
3. When the operation ends with the stack running, the host gets a commit; when it fails or an update is rolled back, an abort. A host that refuses the labels or files (400, 409) blocks the deployment before any container starts, with the host's message.
4. Deleting a stack uninstalls its package on the host (`DELETE /api/apps/{packageId}`); a stopped or missing container does not.

A plain start does not ask the host: the containers keep the values of their last deployment.

### Snapshot

After every start, stop or removal of a container with `app.*` labels in an environment, and after every deploy, the orchestrator sends the host a snapshot of the environment's network (`PUT /api/snapshot`, `Modules:Mfe:HostSyncPath`; running and stopped containers):

```json
{
  "plugins": [ { "client": "core-use-case", "displayName": "UseCases", "containerBaseUrl": "http://orch-gaeco-usecase-use-case-client-1:80", "entrypointPath": "/assets/remoteEntry.js", "exposedModule": "App", "route": "/usecase", "iconPath": "/Usecase.svg", "description": null, "state": "running" } ],
  "containers": [
    { "service": "use-case-server", "labels": { "app.client": "core-use-case", "app.client.kafka": "true" } },
    { "service": "use-case-client", "labels": { "app.client": "core-use-case", "app.mfe.route": "/usecase", "app.mfe.entrypointPath": "/assets/remoteEntry.js" } }
  ]
}
```

- `plugins`: the MFE containers, those with the label `app.mfe.entrypointPath`; `client` is the value of their label `app.client` (`null` when missing).
- `containers`: every container with `app.*` labels, MFEs included, with all its `app.*` labels and its Compose service (else its container name), whoever started it: a Registry Stack, a Custom Stack, a stack started with `docker compose` by hand or a container outside Compose. The platform host itself is left out.
- The snapshot carries no package id: the client ids in the labels identify the clients.

The host completes the clients the labels declare and removes nothing on a snapshot. The orchestrator does not read the labels.

Locally the module is on (`PLATFORM_REGISTRATION_ENABLED=true` in `_docker/.env.example`), and the orchestrator's own MFE carries `app.client=app-orchestrator` in `_docker/docker-compose.override.yml`. The local PlatformConfig Server carries its key in `orchestrator.platform.key` like on a server.

## Name and id

A stack has two names:

- its **id**, the Docker project name `orch-{environment}-{name}`, which every API call uses;
- its **display name**, a free label. Changing it (`PUT /api/stacks/{projectName}` with `stackName`) changes nothing in Docker.

`POST /api/stacks/{projectName}/rename` with `{ "name": "..." }` gives a stack a new id. The workspace with its data, the backups and the operation history move along; the containers are recreated under the new name, so the stack is briefly down, and anything that depends on the name (e.g. Traefik routers built from `STACK_NAME`) changes with it. Moving a stack to another environment changes its id the same way and keeps the name part.

## Protecting a Stack

`PUT /api/stacks/{projectName}/protection` with `{ "isProtected": true }` protects a stack: it cannot be deleted, nor its data, until the protection is lifted. Updates, backups and restores stay allowed.

## Updating a Registry Stack

To update a Registry Stack to a new version:

1. Open the stack detail page.
2. Choose the new version in the update dialog.
3. Confirm – the orchestrator backs the stack up, fetches the new compose file from the registry and redeploys. If the update fails, the stack is restored from that backup and runs the previous version again (see [backups.md](04-backups.md)).

The environment's [version rules](02-environments.md#version-rules) decide which versions are allowed.

## Viewing Container Status

The stack detail page shows the live status of each container within the stack, including state, ports and image. Each container can be started, stopped and restarted on its own, and its logs read (`GET /api/stacks/{projectName}/containers/{containerId}/logs`).
