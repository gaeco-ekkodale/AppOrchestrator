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
import type { BackupSetManifest } from '../models/BackupSetManifest';
import type { CreateNetworkRequest } from '../models/CreateNetworkRequest';
import type { ExportEnvironmentBackupRequest } from '../models/ExportEnvironmentBackupRequest';
import type { NetworkDTO } from '../models/NetworkDTO';
import type { OperationDTO } from '../models/OperationDTO';
import type { RedeployNetworkStacksRequest } from '../models/RedeployNetworkStacksRequest';
import type { RedeployNetworkStacksResponse } from '../models/RedeployNetworkStacksResponse';
import type { RestoreEnvironmentBackupRequest } from '../models/RestoreEnvironmentBackupRequest';
import type { UpdateBackupScheduleRequest } from '../models/UpdateBackupScheduleRequest';
import type { UpdateNetworkRequest } from '../models/UpdateNetworkRequest';
import type { UpdateNetworkResponse } from '../models/UpdateNetworkResponse';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class NetworksService {
    /**
     * Create network.
     * Creates a Docker bridge network with the given name and saves it to the database. The name is immutable and serves as the stable identifier in both Docker and the database.
     * @param requestBody
     * @returns NetworkDTO Network created in Docker and persisted.
     * @throws ApiError
     */
    public static createNetwork(
        requestBody: CreateNetworkRequest,
    ): CancelablePromise<NetworkDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/networks',
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Validation failed.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `A network with this name already exists.`,
            },
        });
    }
    /**
     * List networks.
     * Returns all user-created Docker networks stored in the database, including a summary of stacks assigned to each network.
     * @returns NetworkDTO List of networks.
     * @throws ApiError
     */
    public static listNetworks(): CancelablePromise<Array<NetworkDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/networks',
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Delete network.
     * Removes the Docker network from the daemon by name and deletes the database record. If the network no longer exists in Docker a warning is logged and the DB record is still removed.
     * @param name
     * @returns void
     * @throws ApiError
     */
    public static deleteNetwork(
        name: string,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/api/networks/{name}',
            path: {
                'name': name,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Network not found in database.`,
                409: `Network still has containers attached and cannot be deleted.`,
            },
        });
    }
    /**
     * Get network.
     * Returns the network with the specified name, including its assigned stack summaries.
     * @param name
     * @returns NetworkDTO Network found.
     * @throws ApiError
     */
    public static getNetwork(
        name: string,
    ): CancelablePromise<NetworkDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/networks/{name}',
            path: {
                'name': name,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Network not found.`,
            },
        });
    }
    /**
     * Update network.
     * Updates the environment. Supplied fields replace what is stored; omitted fields are left unchanged. Stacks keep the variables they were started with until they are redeployed, so the response reports whether the variables changed and which stacks are affected.
     * @param name
     * @param requestBody
     * @returns UpdateNetworkResponse Network updated, with the stacks that now run outdated shared variables.
     * @throws ApiError
     */
    public static updateNetwork(
        name: string,
        requestBody: UpdateNetworkRequest,
    ): CancelablePromise<UpdateNetworkResponse> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/api/networks/{name}',
            path: {
                'name': name,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `Validation failed.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `Network not found.`,
            },
        });
    }
    /**
     * Redeploy stacks of an environment.
     * Queues one redeploy per named stack so it picks up the environment's current shared variables. Stopped stacks are skipped unless includeStopped is set, because compose up would start them. With stripSharedVariablesFromEnv, stale copies of those variables are removed from each stack's values first - only where the value still matches. Returns immediately; each entry carries the operation to watch.
     * @param name
     * @param requestBody
     * @returns RedeployNetworkStacksResponse The redeploys were accepted.
     * @throws ApiError
     */
    public static redeployNetworkStacks(
        name: string,
        requestBody: RedeployNetworkStacksRequest,
    ): CancelablePromise<RedeployNetworkStacksResponse> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/networks/{name}/redeploy-stacks',
            path: {
                'name': name,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `No stack named, too many stacks, or a stack is not in this environment.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `No such environment.`,
            },
        });
    }
    /**
     * Back up an environment.
     * Stops every stack of the environment, backs each one up, and starts the ones that were running. The set also keeps the environment's shared variables (secrets only by name) and version rules, so it can be created anew.
     * @param name
     * @returns OperationDTO The backup was accepted.
     * @throws ApiError
     */
    public static createEnvironmentBackup(
        name: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/networks/{name}/backups',
            path: {
                'name': name,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `The environment does not exist.`,
                409: `An operation is running on a stack of the environment.`,
            },
        });
    }
    /**
     * List the backups of an environment.
     * @param name
     * @returns BackupSetManifest Environment backups, newest first.
     * @throws ApiError
     */
    public static listEnvironmentBackups(
        name: string,
    ): CancelablePromise<Array<BackupSetManifest>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/networks/{name}/backups',
            path: {
                'name': name,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Delete an environment backup.
     * @param name
     * @param setId
     * @returns void
     * @throws ApiError
     */
    public static deleteEnvironmentBackup(
        name: string,
        setId: string,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/api/networks/{name}/backups/{setId}',
            path: {
                'name': name,
                'setId': setId,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `There is no such environment backup.`,
            },
        });
    }
    /**
     * Restore an environment backup.
     * Restores every stack of the set into the target environment: existing ones in place after a safety backup, missing ones as new stacks. The environment's variables come from the set; secrets from the request. If one step fails, new stacks are removed, existing ones restored from their safety backups, the variables reset, and an environment created for the restore deleted.
     * @param name
     * @param setId
     * @param requestBody
     * @returns OperationDTO The restore was accepted.
     * @throws ApiError
     */
    public static restoreEnvironmentBackup(
        name: string,
        setId: string,
        requestBody: RestoreEnvironmentBackupRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/networks/{name}/backups/{setId}/restore',
            path: {
                'name': name,
                'setId': setId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                400: `The restore cannot go ahead; the message says why.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `There is no such environment backup.`,
                409: `An operation is running on a stack the restore touches.`,
            },
        });
    }
    /**
     * Export an environment backup.
     * @param name
     * @param setId
     * @param requestBody
     * @returns OperationDTO The export was accepted.
     * @throws ApiError
     */
    public static exportEnvironmentBackup(
        name: string,
        setId: string,
        requestBody: ExportEnvironmentBackupRequest,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/networks/{name}/backups/{setId}/export',
            path: {
                'name': name,
                'setId': setId,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `There is no such environment backup.`,
            },
        });
    }
    /**
     * Download an environment backup export.
     * @param name
     * @param setId
     * @returns any The export file.
     * @throws ApiError
     */
    public static downloadEnvironmentBackupExport(
        name: string,
        setId: string,
    ): CancelablePromise<any> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/networks/{name}/backups/{setId}/export',
            path: {
                'name': name,
                'setId': setId,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `The backup was not exported, or the export has expired.`,
            },
        });
    }
    /**
     * Set the backup schedule of an environment.
     * None, Daily or Weekly at the given time of day (UTC). A scheduled run backs up the whole environment; one that fails is not retried, the next comes on schedule.
     * @param name
     * @param requestBody
     * @returns void
     * @throws ApiError
     */
    public static updateBackupSchedule(
        name: string,
        requestBody: UpdateBackupScheduleRequest,
    ): CancelablePromise<void> {
        return __request(OpenAPI, {
            method: 'PUT',
            url: '/api/networks/{name}/backup-schedule',
            path: {
                'name': name,
            },
            body: requestBody,
            mediaType: 'application/json',
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `The environment does not exist.`,
            },
        });
    }
}
