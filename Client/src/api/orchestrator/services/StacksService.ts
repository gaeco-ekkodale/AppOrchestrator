// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/* generated using openapi-typescript-codegen -- do not edit */
/* istanbul ignore file */
/* tslint:disable */
/* eslint-disable */
import type { BackupManifest } from '../models/BackupManifest';
import type { CheckStackValuesRequest } from '../models/CheckStackValuesRequest';
import type { CheckStackValuesResponse } from '../models/CheckStackValuesResponse';
import type { CloneStackRequest } from '../models/CloneStackRequest';
import type { ContainerDTO } from '../models/ContainerDTO';
import type { ContainerLogsResponseDTO } from '../models/ContainerLogsResponseDTO';
import type { CreateCustomStackRequest } from '../models/CreateCustomStackRequest';
import type { CreateStackRequest } from '../models/CreateStackRequest';
import type { ExportStackBackupRequest } from '../models/ExportStackBackupRequest';
import type { OperationDTO } from '../models/OperationDTO';
import type { ProtectStackRequest } from '../models/ProtectStackRequest';
import type { RenameStackRequest } from '../models/RenameStackRequest';
import type { RestoreStackBackupAsNewRequest } from '../models/RestoreStackBackupAsNewRequest';
import type { RestoreStackBackupRequest } from '../models/RestoreStackBackupRequest';
import type { StackComposeResponse } from '../models/StackComposeResponse';
import type { StackDetailsDTO } from '../models/StackDetailsDTO';
import type { StackDTO } from '../models/StackDTO';
import type { StackRevisionDTO } from '../models/StackRevisionDTO';
import type { UpdateStackComposeRequest } from '../models/UpdateStackComposeRequest';
import type { UpdateStackRequest } from '../models/UpdateStackRequest';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class StacksService {
    /**
     * Check that all required values are set.
     * A required field of the package's env schema is filled by a value of the stack, a secret it already has, a shared variable of its environment, or the schema's default. Changes nothing.
     * @param requestBody
     * @returns CheckStackValuesResponse Whether the values are complete, and which are missing.
     * @throws ApiError
     */
    public static checkStackValues(
        requestBody: CheckStackValuesRequest,
    ): CancelablePromise<CheckStackValuesResponse> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/check-values',
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Neither an existing stack nor a package was named.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `The stack or registry does not exist.`,
            },
        });
    }
    /**
     * Clone stack metadata and workspace.
     * Copies the full workspace of an existing stack - compose, env, package files and volume data - into a new workspace and creates a new stack record. Since the project name is derived from stack name and network, at least one of them must differ from the source. No docker command is executed during cloning.
     * @param projectName
     * @param requestBody
     * @returns StackDTO Clone was created successfully.
     * @throws ApiError
     */
    public static cloneStack(
        projectName: string,
        requestBody: CloneStackRequest,
    ): CancelablePromise<StackDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/clone',
            path: {
                'projectName': projectName,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Neither name nor network differs from the source.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Source managed stack does not exist for the provided project name.`,
                409: `Target stack name already exists on the target network.`,
            },
        });
    }
    /**
     * Deploy stack from custom compose.
     * Reserves the stack and queues a deployment from raw docker-compose content supplied by the client. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.
     * @param requestBody
     * @returns OperationDTO Deployment was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static createCustomStack(
        requestBody: CreateCustomStackRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/custom',
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Request payload validation failed, or the environment does not exist.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Another stack already uses the same derived project name.`,
            },
        });
    }
    /**
     * Deploy stack from registry package.
     * Validates the request, reserves the stack, and queues the deployment. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.
     * @param requestBody
     * @returns OperationDTO Deployment was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static createStack(
        requestBody: CreateStackRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks',
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Request payload validation failed, the version is outside the network's release channel, or a required value is missing.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Referenced registry does not exist.`,
                409: `Another stack already uses the same derived project name.`,
            },
        });
    }
    /**
     * List stacks.
     * Returns persisted stacks enriched with live Docker status. Additionally includes Docker-discovered stacks that have no database record, reported as External source.
     * @returns StackDTO Stack list including persisted metadata and live status.
     * @throws ApiError
     */
    public static getAllStacks(): CancelablePromise<Array<StackDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks',
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Delete stack.
     * Queues removal of all Docker containers and networks for the compose project, of the workspace directory, and of the database record if one exists. Returns immediately; the stack reports Deleting until the operation finishes.
     * @param projectName
     * @returns OperationDTO Removal was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static deleteStack(
        projectName: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/api/stacks/{projectName}',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Another operation is already running for this stack, or the stack is protected.`,
            },
        });
    }
    /**
     * Get stack by project name.
     * Loads one stack by project name, resolves current runtime status and container list from Docker, and returns the stack's current values. Falls back to Docker-discovered external stacks when no managed DB entry exists.
     * @param projectName
     * @returns StackDetailsDTO Detailed stack payload including env key-value pairs and containers.
     * @throws ApiError
     */
    public static getStack(
        projectName: string,
    ): CancelablePromise<StackDetailsDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No stack exists for the provided project name.`,
            },
        });
    }
    /**
     * Update stack.
     * Validates a partial update and queues it. A version update fetches a new compose file from the linked registry and applies it with backup handling. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.
     * @param projectName
     * @param requestBody
     * @returns OperationDTO Update was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static updateStackEndpoint(
        projectName: string,
        requestBody: UpdateStackRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/api/stacks/{projectName}',
            path: {
                'projectName': projectName,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `No supported fields were provided, a custom stack attempted a version update, or the version is outside the network's release channel.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Stack was not found.`,
                409: `The new name is taken, or another operation is already running for this stack.`,
            },
        });
    }
    /**
     * Delete stack volumes.
     * Queues a stop of the compose project followed by removal of all its Docker volumes. Returns immediately; the Location header points at the operation.
     * @param projectName
     * @returns OperationDTO Removal was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static deleteStackVolumes(
        projectName: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/api/stacks/{projectName}/volumes',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Another operation is already running for this stack, or the stack is protected.`,
            },
        });
    }
    /**
     * Get compose and env for stack.
     * Loads the editable docker-compose.yml from the workspace and the stack's current values of a custom stack identified by docker project name.
     * @param projectName
     * @returns StackComposeResponse Compose and env content for the stack.
     * @throws ApiError
     */
    public static getCompose(
        projectName: string,
    ): CancelablePromise<StackComposeResponse> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/compose',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter is invalid, or the stack is registry-managed and does not support direct compose editing.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No managed stack exists for the provided project name.`,
            },
        });
    }
    /**
     * Update compose and env for stack.
     * Queues writing a new docker-compose.yml and values for a custom stack and re-applying it, with a workspace backup taken first. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.
     * @param projectName
     * @param requestBody
     * @returns OperationDTO Update was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static updateStackComposeEndpoint(
        projectName: string,
        requestBody: UpdateStackComposeRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/api/stacks/{projectName}/compose',
            path: {
                'projectName': projectName,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Invalid payload, or the stack is registry-managed.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No managed stack exists for the provided project name.`,
                409: `Another operation is already running for this stack.`,
            },
        });
    }
    /**
     * List the operations of a stack.
     * Returns the stored history of operations on this project name, newest first, including ones from before the last restart.
     * @param projectName
     * @param limit
     * @returns OperationDTO Operations, newest first.
     * @throws ApiError
     */
    public static listStackOperations(
        projectName: string,
        limit: number,
    ): CancelablePromise<Array<OperationDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/operations',
            path: {
                'projectName': projectName,
            },
            query: {
                'limit': limit,
            },
            errors: {
                400: `Route or query parameter is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * List the revisions of a stack's values.
     * Every install, update and change of values records a revision. The newest one is in effect.
     * @param projectName
     * @returns StackRevisionDTO Revisions, newest first.
     * @throws ApiError
     */
    public static listStackRevisions(
        projectName: string,
    ): CancelablePromise<Array<StackRevisionDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/revisions',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No managed stack exists for the provided project name.`,
            },
        });
    }
    /**
     * Protect a stack from deletion.
     * A protected stack cannot be deleted, nor its data, until the protection is lifted. Updates, backups and restores stay allowed.
     * @param projectName
     * @param requestBody
     * @returns void
     * @throws ApiError
     */
    public static protectStack(
        projectName: string,
        requestBody: ProtectStackRequest,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/api/stacks/{projectName}/protection',
            path: {
                'projectName': projectName,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No managed stack exists for the provided project name.`,
            },
        });
    }
    /**
     * Rename a stack's id.
     * Moves the workspace with its data, the backups and the operation history to the new project name. The containers are recreated under the new name, so anything that depends on the name (e.g. Traefik routers built from STACK_NAME) changes with it, and the stack is briefly down.
     * @param projectName
     * @param requestBody
     * @returns OperationDTO The rename was accepted.
     * @throws ApiError
     */
    public static renameStack(
        projectName: string,
        requestBody: RenameStackRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/rename',
            path: {
                'projectName': projectName,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No managed stack exists for the provided project name.`,
                409: `The new name is taken, or another operation is running.`,
            },
        });
    }
    /**
     * Renew stack credentials.
     * Asks the lifecycle hooks for new credentials of the stack (e.g. a new client secret from the platform host), then redeploys it. Returns immediately; poll the operation for the outcome.
     * @param projectName
     * @returns OperationDTO The renewal was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static renewStackCredentials(
        projectName: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/credentials/renew',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Another operation is already running for this stack.`,
            },
        });
    }
    /**
     * Restart stack.
     * Queues a restart of all containers for the compose project identified by projectName. Returns immediately; poll the operation for the outcome.
     * @param projectName
     * @returns OperationDTO Restart was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static restartStack(
        projectName: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/restart',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Another operation is already running for this stack.`,
            },
        });
    }
    /**
     * Start stack.
     * Queues a start of all stopped containers for the compose project identified by projectName. Returns immediately; poll the operation for the outcome.
     * @param projectName
     * @returns OperationDTO Start was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static startStack(
        projectName: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/start',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Another operation is already running for this stack.`,
            },
        });
    }
    /**
     * Stop stack.
     * Queues a stop of all running containers for the compose project identified by projectName, without removing them. Returns immediately; poll the operation for the outcome.
     * @param projectName
     * @returns OperationDTO Stop was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static stopStack(
        projectName: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/stop',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter projectName is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Another operation is already running for this stack.`,
            },
        });
    }
    /**
     * Get container by id.
     * Returns one container from a stack by matching short/full id or container name.
     * @param projectName
     * @param containerId
     * @returns ContainerDTO Container found.
     * @throws ApiError
     */
    public static getStackContainerEndpoint(
        projectName: string,
        containerId: string,
    ): CancelablePromise<ContainerDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/containers/{containerId}',
            path: {
                'projectName': projectName,
                'containerId': containerId,
            },
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Container was not found in the specified stack.`,
            },
        });
    }
    /**
     * Get container logs.
     * Returns log lines for a container with cursor-based incremental polling. Use 'since' from the previous response as the next request cursor.
     * @param projectName
     * @param containerId
     * @param since
     * @param tail
     * @param limit
     * @returns ContainerLogsResponseDTO Container logs response with next cursor.
     * @throws ApiError
     */
    public static getStackContainerLogsEndpoint(
        projectName: string,
        containerId: string,
        since?: string | null,
        tail?: number | null,
        limit?: number | null,
    ): CancelablePromise<ContainerLogsResponseDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/containers/{containerId}/logs',
            path: {
                'projectName': projectName,
                'containerId': containerId,
            },
            query: {
                'since': since,
                'tail': tail,
                'limit': limit,
            },
            errors: {
                400: `Route parameters are missing or query values are invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Container was not found in the specified stack.`,
            },
        });
    }
    /**
     * List containers for a stack.
     * Queries the Docker Engine API for all containers (including stopped) that belong to the compose project identified by route id (docker project name).
     * @param projectName
     * @returns ContainerDTO List of containers with state, status and port information.
     * @throws ApiError
     */
    public static listStackContainersEndpoint(
        projectName: string,
    ): CancelablePromise<Array<ContainerDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/containers',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Route parameter id is missing.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Restart container.
     * Stops then starts a single container that belongs to the given stack.
     * @param projectName
     * @param containerId
     * @returns void
     * @throws ApiError
     */
    public static restartStackContainerEndpoint(
        projectName: string,
        containerId: string,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/containers/{containerId}/restart',
            path: {
                'projectName': projectName,
                'containerId': containerId,
            },
            errors: {
                400: `Route parameters are missing.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Start container.
     * Starts a single Docker container that belongs to the compose project identified by projectName.
     * @param projectName
     * @param containerId
     * @returns void
     * @throws ApiError
     */
    public static startStackContainerEndpoint(
        projectName: string,
        containerId: string,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/containers/{containerId}/start',
            path: {
                'projectName': projectName,
                'containerId': containerId,
            },
            errors: {
                400: `Route parameters are missing.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Container was not found in the specified stack.`,
            },
        });
    }
    /**
     * Stop container.
     * Stops a single Docker container that belongs to the compose project identified by projectName.
     * @param projectName
     * @param containerId
     * @returns void
     * @throws ApiError
     */
    public static stopStackContainerEndpoint(
        projectName: string,
        containerId: string,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/containers/{containerId}/stop',
            path: {
                'projectName': projectName,
                'containerId': containerId,
            },
            errors: {
                400: `Route parameters are missing.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Container was not found in the specified stack.`,
            },
        });
    }
    /**
     * Restore a backup as a new stack.
     * Workspace, values and data come from the backup, secrets from the request. Before anything changes: the environment must exist, the name be free, the backup's registry be registered here, its version allowed by the environment, and every required value set.
     * @param projectName
     * @param backupId
     * @param requestBody
     * @returns OperationDTO The restore was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static restoreStackBackupAsNew(
        projectName: string,
        backupId: string,
        requestBody: RestoreStackBackupAsNewRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/backups/{backupId}/restore-as',
            path: {
                'projectName': projectName,
                'backupId': backupId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `The restore cannot go ahead; the message says why.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `There is no such backup.`,
                409: `A stack with that name already exists in the environment.`,
            },
        });
    }
    /**
     * Export a backup.
     * Queues writing the backup as one file (ZIP, or encrypted with the given password). Download it with GET on the same path once the operation has finished. Exports are deleted after a day.
     * @param projectName
     * @param backupId
     * @param requestBody
     * @returns OperationDTO The export was accepted.
     * @throws ApiError
     */
    public static exportStackBackup(
        projectName: string,
        backupId: string,
        requestBody: ExportStackBackupRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/backups/{backupId}/export',
            path: {
                'projectName': projectName,
                'backupId': backupId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `There is no such backup.`,
            },
        });
    }
    /**
     * Download a backup export.
     * @param projectName
     * @param backupId
     * @returns any The export file.
     * @throws ApiError
     */
    public static downloadStackBackupExport(
        projectName: string,
        backupId: string,
    ): CancelablePromise<any> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/backups/{backupId}/export',
            path: {
                'projectName': projectName,
                'backupId': backupId,
            },
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `The backup was not exported, or the export has expired.`,
            },
        });
    }
    /**
     * Back up a stack.
     * Queues a backup. A running stack is stopped for the copy and started again. Secrets are not in the backup, only their names.
     * @param projectName
     * @returns OperationDTO The backup was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static createStackBackup(
        projectName: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/backups',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No managed stack exists for the provided project name.`,
                409: `Another operation is already running for this stack.`,
            },
        });
    }
    /**
     * List the backups of a stack.
     * Also lists backups of a stack that no longer exists.
     * @param projectName
     * @returns BackupManifest Backups, newest first.
     * @throws ApiError
     */
    public static listStackBackups(
        projectName: string,
    ): CancelablePromise<Array<BackupManifest>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/stacks/{projectName}/backups',
            path: {
                'projectName': projectName,
            },
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Delete a backup.
     * @param projectName
     * @param backupId
     * @returns void
     * @throws ApiError
     */
    public static deleteStackBackup(
        projectName: string,
        backupId: string,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/api/stacks/{projectName}/backups/{backupId}',
            path: {
                'projectName': projectName,
                'backupId': backupId,
            },
            errors: {
                400: `Bad Request`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `There is no such backup.`,
            },
        });
    }
    /**
     * Restore a backup into its stack.
     * Takes a safety backup, stops the stack, empties its data folders and puts the backup back. If the stack does not come up, the safety backup is put back. Secrets stay as they are.
     * @param projectName
     * @param backupId
     * @param requestBody
     * @returns OperationDTO The restore was accepted. The Location header points at the operation.
     * @throws ApiError
     */
    public static restoreStackBackup(
        projectName: string,
        backupId: string,
        requestBody: RestoreStackBackupRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/stacks/{projectName}/backups/{backupId}/restore',
            path: {
                'projectName': projectName,
                'backupId': backupId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `The backup holds data of another version and acceptVersionMismatch was not set.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `The stack or the backup does not exist.`,
                409: `Another operation is already running for this stack.`,
            },
        });
    }
}
