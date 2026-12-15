# Data model

The orchestrator keeps what it manages in PostgreSQL (EF Core, `AppOrchestratorDbContext` in
`Server/Infrastructure`) and the workspaces of the stacks on disk.

## Entities

| Entity | What |
| --- | --- |
| `Stack` | Abstract base, table-per-hierarchy with `RegistryStack` and `CustomStack`: display name, `DockerProjectName` (the id, `orch-{environment}-{name}`), environment, protection, the project that owns it |
| `RegistryStack` | Deployed from a package: `AppRegistryId`, `PackageId`, `PackageVersion` |
| `CustomStack` | Deployed from a compose file of the user |
| `StackRevision` | The values of a stack per install, update or change, with who, why and the package version; secrets encrypted. The newest is in effect; `Orchestrator:RevisionRetention` (20) are kept |
| `Network` | An environment: the Docker network name, shared variables (secrets encrypted), version rules, backup schedule |
| `AppRegistry` | A package source: name, base URL, optional API key (encrypted) |
| `ContainerRegistry` | Name and server address; the credentials live in Docker's credential store, not in the database |
| `OperationRecord` | The history of operations with state, step, who requested it, error and log |
| `OpenDeployment` | A deployment the platform host has prepared but not yet committed |
| `Project`, blueprint runs | A project's blueprint and the runs that applied it |

Secrets are encrypted with ASP.NET Core Data Protection; the keys are under `{RootPath}/dp-keys` and
must be backed up together with the database.

## Files

| Path | What |
| --- | --- |
| `{RootPath}/stacks/<project>/` | The workspace of a stack: `docker-compose.yml`, `.env.schema.yaml`, icon, `package_files/` (the files a package declares under `packageFiles`), `docker-compose.hooks.yml`, `volumes/` (the stack's data) |
| `{RootPath}/backups/<project>/<backupId>/` | Backups ([Backups](../user/04-backups.md)), or below `Orchestrator:BackupRoot` |
| `{RootPath}/dp-keys` | Data Protection keys |
| `/root/.docker` | Docker's credential store for the container registries |
| `/var/run/docker.sock` | The Docker socket |

The values of a stack live in PostgreSQL, not in a `.env` file of the workspace; they are passed to
`docker compose` in its process environment.
