# Configuration

## API

| Setting | Default | What |
| --- | --- | --- |
| `Postgres__Host`, `Port`, `User`, `Password`, `Database` | | the database |
| `Keycloak__Host`, `Keycloak__Realm`, `Keycloak__ClientId` | | token validation and the Swagger UI login (public client) |
| `Auth__Enabled` | `true` | `false` only for local development: every request runs as a local admin |
| `Orchestrator__RootPath` | `/orchestrator` | workspaces, backups and Data Protection keys |
| `Orchestrator__BackupRoot` | `{RootPath}/backups` | where backups are kept |
| `Orchestrator__TraefikNetwork` | | the external Traefik network |
| `Orchestrator__DockerHostUri` | `unix:///var/run/docker.sock` | the Docker daemon, also `DOCKER_HOST` of the compose subprocesses |
| `Orchestrator__DockerCliPath` | `docker` | the Docker CLI |
| `Orchestrator__ComposeCommandTimeout` | `00:10:00` | the longest a compose command may run |
| `Orchestrator__RevisionRetention` | `20` | value revisions kept per stack |
| `Orchestrator__OperationHistoryRetention` | `90.00:00:00` | how long finished operations are kept |
| `Orchestrator__BackupRetentionManual`, `…Scheduled`, `…BeforeUpdate`, `…BeforeRestore` | `5`, `7`, `3`, `3` | backups kept per stack and reason |
| `Modules__Mfe__Enabled` | `true` | the snapshot of MFE containers and `app.*` labels to the platform host |
| `Modules__Mfe__HostSyncPath` | `/api/snapshot` | where the snapshot goes |
| `Modules__PlatformRegistration__Enabled` | `false` | register every deployment with the platform host of its environment (`PLATFORM_REGISTRATION_ENABLED` in the compose files) |
| `Modules__PlatformHost__FilesFolder` | `gaeco` | the folder of the package files sent to the platform host |

## Client

The client takes `VITE_API_URL`, `VITE_MOUNT_PATH`, `VITE_KEYCLOAK_AUTHORITY`,
`VITE_KEYCLOAK_CLIENT_ID` and `VITE_AUTH_DISABLED` from the container environment: the container's
entrypoint writes them into the built files, so one image serves every environment.

## Labels

- The platform host needs no setting: the orchestrator finds it by its label
  `orchestrator.platform=true` and sends the key of its label `orchestrator.platform.key` as header
  `X-Platform-Key`.
- The client container carries `app.client=app-orchestrator` and the `app.mfe.*` labels, so the
  PluginHost shows it.

The server installation (`docker-compose.server.yml`, `.env.server`) is in
[Server installation](../user/07-server-installation.md).
