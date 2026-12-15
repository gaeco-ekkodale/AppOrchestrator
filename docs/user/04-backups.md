# Backups

A backup holds one stack completely: its workspace (compose file, env schema, icon, package files), its data under `volumes/` and its values. Secrets are not in a backup – only their names.

Backups are stored under `{RootPath}/backups/{projectName}/{backupId}/`, outside the workspaces, so renaming or deleting a stack does not delete its backups.

## What a backup contains

```text
<backupId>/
  manifest.json              when, why, by whom, stack, environment, package version,
                             data folders with size and checksum, secret names,
                             shared variable names, mounts that are not backed up
  values.json                the stack's values without secrets
  workspace/
    docker-compose.yml
    .env.schema.yaml
    icon.<ext>
    package_files/
    volumes/<folder>.tar     one TAR per data folder, with owners and permissions
```

Only data under `volumes/` is backed up. Mounts outside it (a host path, the Docker socket, a named volume) are listed in the manifest as not backed up.

## Taking a backup

`POST /api/stacks/{projectName}/backups` queues a backup. A running stack is stopped for the copy, so database files are consistent, and started again afterwards.

Before every version update and every change of a custom stack's compose file, a backup is taken automatically. If the update fails, the stack is restored from it completely – workspace, values and data – and runs the previous version again.

## Restoring

`POST /api/stacks/{projectName}/backups/{backupId}/restore` restores a backup into its stack:

| Mode | What is put back |
| --- | --- |
| `Full` (default) | workspace, values and data; the stack runs the package version of the backup |
| `DataOnly` | only the data; compose file, values and version stay. If the backup comes from another version, set `acceptVersionMismatch` – the application may not read the data, and that risk is yours |

A safety backup is taken first. If the restored stack does not come up, the safety backup is put back. Secrets stay as they are.

## Moving a stack to another environment or instance

`POST /api/stacks/{projectName}/backups/{backupId}/restore-as` creates a **new** stack from a backup, under another name or in another environment. Send `stackName`, `networkName` and the `secrets` – they are not in the backup. Before anything changes the orchestrator checks that the environment exists, the name is free, the backup's registry is registered here, the environment allows its version, and every required value is set. If the new stack does not come up, nothing of it remains.

To move to another instance:

1. `POST /api/stacks/{projectName}/backups/{backupId}/export` with an optional `password` writes the backup as one file. Without a password it is a ZIP; with one it is encrypted (AES-256-GCM, key derived from the password).
2. `GET /api/stacks/{projectName}/backups/{backupId}/export` downloads it. Exports are deleted after a day.
3. On the other instance, `POST /api/backups/import` with the file as raw request body, and the password in the header `X-Backup-Password`. Every path is checked and every backup verified before anything is stored.
4. Restore it there with `restore-as`.

## Backing up a whole environment

`POST /api/networks/{name}/backups` backs up every stack of an environment **at the same moment**: all are stopped, each is backed up, and the ones that were running are started again. Stacks that hold data depending on each other – a broker and the databases that consumed its messages – then match. The set also keeps the environment's shared variables (secrets only by name) and version rules, so the environment can be created anew from it.

`PUT /api/networks/{name}/backup-schedule` with `interval` (`None`, `Daily`, `Weekly`) and `timeUtc` backs the environment up on its own. A scheduled run that fails is not retried; the next one comes on schedule.

### Restoring an environment

`POST /api/networks/{name}/backups/{setId}/restore` restores every stack of the set into `targetNetwork` (default: the same environment; created if it does not exist):

- Stacks that exist there are restored in place after a safety backup; missing ones are created.
- The environment's variables come from the set; secret ones from `sharedSecrets`, secrets of stacks from `stackSecrets` (by stack name). Stacks restored in place keep their secrets.
- It is one **transaction**: if one step fails, new stacks are removed, existing ones restored from their safety backups, the variables reset, and an environment created for the restore deleted.

Environment backups are exported and imported like stack backups: `POST`/`GET /api/networks/{name}/backups/{setId}/export`, then `POST /api/backups/import`.

## Retention

Per stack and per reason the newest backups are kept: 5 manual, 7 scheduled, 3 before updates, 3 safety backups before restores. The same numbers apply to environment backups per environment; a stack backup that belongs to an environment backup is kept as long as the environment backup. Imported backups are kept until deleted. Configure with `Orchestrator:BackupRetention*`.

## Backing up the orchestrator itself

The orchestrator cannot back itself up. Whoever installed it backs up its PostgreSQL database and the Data Protection keys under `{RootPath}/dp-keys` together – without the keys, the secrets in the database cannot be read.
