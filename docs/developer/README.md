# App Orchestrator: developer documentation

The App Orchestrator is a .NET 10 API and a React client that control the Docker daemon of the host
they run on: they deploy packages from app registries as Docker Compose stacks, group them into
environments and back them up. On a gaeco platform it is the deployment plane that registers every app
with the platform host.

- [Architecture](01-architecture.md): parts, operations, deployments and the platform host, the client
- [Interfaces](02-interfaces.md): REST API, operation stream, the platform host, app registries
- [Data model](03-data-model.md): entities, secrets, files on disk
- [Configuration](04-configuration.md): settings of the API and the client, labels
- [Development](05-development.md): local stack, running without Docker, tests, migrations
