# Registries

The App Orchestrator supports two types of registries:

1. **App Registries**: Sources for deployable application packages (servers with the app registry API).
2. **Container Registries**: Docker image registries for pulling private images (e.g. a private Docker Hub repository or a cloud registry).

---

## App Registries

An **App Registry** is a connected app registry server that the orchestrator can pull packages from. It is used to browse available applications in the **App Store** and to deploy Registry Stacks.

### Viewing App Registries

Open **App Registries** in the navigation bar.

### Adding an App Registry

1. Open **App Registries → Add registry**.
2. Enter a **Name** (display label).
3. Enter the **Base URL** of the app registry API (e.g., `https://registry.example.com`).
4. Optionally enter an **API key**, if the registry requires one; it is stored encrypted.
5. Save.

The App Store reads the packages of all app registries through the orchestrator API (`GET /api/app-registries/{registryId}/applications`).

### Editing / Deleting an App Registry

From the Registries list, use the edit or delete actions on any entry.

> **Note:** Deleting an App Registry does **not** stop or delete any stacks that were deployed from it. Those stacks remain but lose their registry link.

---

## Container Registries

A **Container Registry** stores Docker images. If your application packages reference images from a private registry, the orchestrator must authenticate with that registry before pulling images.

Credentials are **not stored** in the database – they are passed once during registration and stored in the Docker credential store on the host.

### Adding a Container Registry

1. Open **Container Registries** and add a registry.
2. Enter a **Name** (display label).
3. Enter the **Server Address** (e.g. `registry.example.com`).
4. Enter your **Username** and **Password** (or access token).
5. Click **Save**.

The orchestrator will immediately run `docker login` on the host with the provided credentials. The credentials are then managed by Docker's credential store. `POST /api/container-registries/test` checks credentials without saving them.

### Editing / Deleting a Container Registry

From the Container Registries list, use the edit or delete actions on any entry. Deleting a registry entry runs `docker logout` for the corresponding server address.
