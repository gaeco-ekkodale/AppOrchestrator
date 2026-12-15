# Environments (Networks)

An **Environment** in the App Orchestrator corresponds to a **Docker network**. Environments are used to group stacks that belong together and to share common configuration (environment variables) across all stacks within a group.

## Why Environments?

When multiple stacks need to communicate with each other (e.g., a backend and a frontend), they must be on the same Docker network. The Orchestrator manages this by letting you define named environments.

Additionally, you can define **shared environment variables** on an environment. These variables are automatically handed to every stack deployed on that network – avoiding repetitive configuration.

### Secret variables

Mark a shared variable as **secret** for passwords and keys (the lock button next to its value). A secret is stored encrypted, never shown again and left out of backups – the API only reports that it is set. In the form a stored secret stays empty and keeps its value; type a new one to change it. Via the API, send it without a value to keep it. Sharing a secret field from a stack's configuration (expert view) shares it as a secret.

### Version rules

An environment decides which package versions its stacks may run. The orchestrator checks the rules on every install, update and restore as a new stack, whoever calls the API:

| Rule | Default | Effect |
| --- | --- | --- |
| Allowed version suffixes | all | only versions with one of the suffixes, e.g. `-test`; an empty suffix means stable versions |
| Allow pre-releases | yes | refuse versions the registry marks as pre-release |
| Require fixed image tags | no | refuse packages whose compose file uses an image without tag, with `latest*` or with a tag from a variable |
| Allow downgrades | yes | refuse updating a stack to an older version |

Set them on the **Versions** tab of the environment's page, or with `POST /api/networks` and `PUT /api/networks/{name}`.

## Viewing Environments

Open **Environments** in the navigation bar to see all managed networks.

## Creating an Environment

1. Click **New environment**.
2. Enter a **Name** (used as the Docker network name). The name must start with a letter or digit and may only contain alphanumeric characters, underscores, dots, and hyphens.
3. Click **Create**.

The Docker network is created immediately on the host, and the environment's page opens. The API (`POST /api/networks`) also accepts shared variables and version rules on create.

## Editing an Environment

Click an environment in the list to open its page:

- **Shared Variables:** add, change, remove and mark variables as secret. After saving, the stacks that still run the old values are offered for a redeploy.
- **Versions:** the allowed version suffixes and the version rules above.

> **Note:** The environment name (Docker network name) is immutable after creation. To rename, delete and recreate the environment.

## Deleting an Environment

Delete an environment from the list, or with `DELETE /api/networks/{name}`. The Docker network is removed from the host.

> **Warning:** Deleting an environment while stacks are still assigned to it may leave those stacks without a valid network configuration.

## Assigning a Stack to an Environment

When deploying a new stack, select the environment in the **Network** field. An existing stack moves to another environment with `PUT /api/stacks/{projectName}` and `networkName`; its id changes with it (see [stacks.md](01-stacks.md#name-and-id)).

## Redeploying after a change

`POST /api/networks/{name}/redeploy-stacks` redeploys the stacks of an environment, e.g. after its shared variables changed (`dockerProjectNames` to pick some, `includeStopped`, `forceRecreate`). Stacks an operation is running on are skipped and named in the answer.
