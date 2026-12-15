# Installing on a server

`_docker/docker-compose.server.yml` starts the orchestrator with its own Keycloak and two PostgreSQL databases behind Traefik.

## Before the first start

The server needs Docker Engine 25 or newer and a Traefik in the external network `traefik-proxy` with the entrypoint `https` and the certificate resolver `letsencrypt`.

Put `docker-compose.server.yml`, `keycloak/orchestrator-realm.json` and a copy of `.env.server` named `.env` into one folder. In `.env` set:

- the host names `KEYCLOAK_SERVER_HOSTNAME`, `ORCHESTRATOR_SERVER_HOSTNAME`, `ORCHESTRATOR_CLIENT_HOSTNAME`;
- `ORCHESTRATOR_SERVER_TAG` and `ORCHESTRATOR_CLIENT_TAG` to the release to install. Server and client are versioned separately; `latest` would change under a running installation;
- the three secrets, e.g. `openssl rand -hex 32` each.

Compose refuses to start while one of them is missing. Everything else is fixed in the compose file: the images (`image:`; change them to pull from your own registry), data in `./volumes`, Docker at `/var/run/docker.sock`, the Keycloak admin `admin`, platform registration on.

```bash
docker compose -f docker-compose.server.yml --env-file .env up -d
```

## The realm

On its first start Keycloak imports `_docker/keycloak/orchestrator-realm.json`. A realm that already exists is left as it is, so later changes are made in Keycloak, not in the file.

| In the realm | Purpose |
| --- | --- |
| group `/Admin` | may use the whole API; every endpoint requires it |
| group `/User` | may sign in, but has no access to the API |
| client `orchestrator-client` | browser login of the UI (public, PKCE), and the login in the Swagger UI of the API (`Keycloak__ClientId`) |

The realm serves only the login of people (and of scripts, see below). The orchestrator itself needs no client there: it signs in at the platform hosts with their key.

The browser client writes the groups into the token as claim `groups`.

The realm has no people yet. Sign in to the Keycloak admin console as `admin`, open the realm `orchestrator`, create a user and add it to `/Admin`.

The realm export lists Keycloak's default client scopes (`acr`, `basic`, `email`, `profile`, `roles`, `web-origins`) itself: an export that names any client scope gets no defaults from Keycloak.

### Further realms

Keycloak imports every `*-realm.json` in the folder `keycloak/`, so other services can have a realm of their own in this Keycloak, e.g. the App Registry. Put the file next to `orchestrator-realm.json` and restart Keycloak:

```bash
docker compose -f docker-compose.server.yml --env-file .env restart keycloak
```

Such a file can also be imported in the admin console instead (*Create realm*, *Resource file*).

A realm that already exists is not imported again; later changes are made in Keycloak.

## Platform host

An environment may run a platform host: the container in the environment's network with the label `orchestrator.platform=true`. It carries its key in the label `orchestrator.platform.key`, a secret its package generates per environment; the orchestrator reads it there and sends it as header `X-Platform-Key` with every call. Nothing has to be set up for it in the orchestrator or its realm. A host without the label, or one that refuses its key (401), shows as a notice at the environment.

Every deployment of a package registers its `app.*` labels with the platform host before the containers start and passes the variables the host returns, if any, into the containers, without writing them to disk. See [stacks.md](01-stacks.md#platform-registration).

## Calling the API from a script

The realm has no client for scripts. For one, create a confidential client in the realm `orchestrator` with only *Service accounts roles* enabled, add the groups mapper (type *Group Membership*, claim `groups`, full path on) and an audience mapper for `account`, and put its service account into `/Admin`. The script then gets a token with client credentials and sends it as bearer token:

```bash
TOKEN=$(curl -s https://$KEYCLOAK_SERVER_HOSTNAME/realms/orchestrator/protocol/openid-connect/token   -d grant_type=client_credentials   -d client_id=<client>   -d client_secret=<secret> | jq -r .access_token)

curl -H "Authorization: Bearer $TOKEN" https://$ORCHESTRATOR_SERVER_HOSTNAME/api/stacks
```

Operations started this way name `service-account-<client>` as the one who requested them.
