# Projects and blueprints

A **project** is several stacks in one environment that belong together, for example an application with its database and broker. Its **blueprint** is a YAML file that names, for each stack, the package, the version and the values. Applying the blueprint brings the environment to that state: missing stacks are installed, differing ones updated, the rest left alone.

## The blueprint

```yaml
project:
  name: shop                 # lower-case letters, digits, hyphens
  network: prod              # the environment
  steps:
    - apps:                  # packages of a step are applied side by side
        - registryUrl: https://registry.example
          packageId: postgres
          version: 16.4.0
          stackName: db      # optional; defaults to the package id
          protected: true    # optional; the stack cannot be deleted
        - registryUrl: https://registry.example
          packageId: kafka
          version: 3.8.0
    - apps:                  # starts only after the step before succeeded
        - registryUrl: https://registry.example
          packageId: shop-api
          version: 2.1.0
          env:
            LOG_LEVEL: info
```

Steps run one after the other. A step starts only when every package of the previous one is up. A file with `project.apps` instead of `steps` is read as one step.

Secrets never belong in the blueprint. They are sent with the request, per stack name.

## Planning

`POST /api/projects/{name}/plan` with `blueprint` (the YAML) and `secrets` changes nothing. For each package it says:

- `action`: `Install`, `Update` (version or values differ) or `Unchanged`;
- `problems`: anything that stands in the way – the registry is not registered here, the stack belongs to another project or is a different package, the environment's version rules refuse the version, or a required value is missing.

`notInBlueprint` lists stacks the project owns that the blueprint no longer names.

## Applying

`POST /api/projects/{name}/runs` with `blueprint`, `secrets` and optionally `prune` queues the run as one operation. It plans again first; if the plan has problems, the request is refused with `400` before anything changes.

The run is a transaction:

1. Every stack that will be updated is backed up first, all of them before the first one changes.
2. The steps are applied in order.
3. If one package fails, the run is undone: stacks it installed are removed, stacks it updated are restored from their backup – workspace, values and data – and started again. The run then reads `RolledBack`; if something could not be undone, `RollbackFailed`, and the backups are kept for a manual restore.
4. On success the project keeps the blueprint and owns its stacks.

With `prune`, stacks in `notInBlueprint` are removed afterwards, each after a backup. A protected stack is not removed. A stack that cannot be removed is reported in the log; the run still stands.

While the run is going, no other operation can touch the project or its stacks.

## Following a run

- `GET /api/projects/{name}/runs` – the runs of the project, newest first.
- `GET /api/projects/{name}/runs/{runId}` – one run: status, the blueprint it applied, and per stack what was done (`Done`, `Failed`, `RolledBack`, `Removed`, `Skipped`), from which version to which, and the backup taken.

The operation of the run (`operationId`) carries the log.

## Exporting what runs

`GET /api/projects/{name}/blueprint` writes the project as a blueprint, with the versions and values that actually run. Secrets are left out. Stacks the project owns that its last blueprint did not list come last. Applied to another environment or instance – with the secrets – it sets up the same project there.
