# App Orchestrator: user guide

The App Orchestrator installs and runs applications on a Docker host without anyone having to write
Docker commands: it deploys packages from an app registry (or a compose file of your own) as
**stacks**, groups them into **environments** with shared settings, backs them up and restores them,
and applies whole **projects** in one step. On a gaeco platform it also registers the apps it deploys
with the platform.

## Getting started

- **Next to the gaeco platform** the orchestrator runs at http://localhost:3000, without a login (see
  the [gaeco quick start](https://github.com/gaeco-ekkodale/gaeco)).
- **On a server** it runs with its own Keycloak behind Traefik: [server installation](07-server-installation.md).
  Sign in with a user of the group `/Admin`.

The navigation bar has **Stacks**, **App Store** and **Environments** on the left, **App Registries**
and **Container Registries** on the right. Everything the UI does is also available through the
[API](06-api-reference.md).

## Pages

- [Stacks](01-stacks.md): deploying, starting, stopping, updating, renaming and protecting stacks; the platform registration
- [Environments](02-environments.md): environments (Docker networks), shared variables and secrets, version rules
- [Registries](03-registries.md): app registries (package sources) and container registries (image pulls)
- [Backups](04-backups.md): backing up and restoring stacks and whole environments, moving them to another instance
- [Projects](05-projects.md): several stacks applied together from a blueprint
- [API reference](06-api-reference.md): the REST API
- [Server installation](07-server-installation.md): installing the orchestrator on a server, its Keycloak realm, calling the API from a script

Preparing a whole gaeco platform from empty is described in the
[gaeco user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user).
