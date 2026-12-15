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
import type { OperationDTO } from '../models/OperationDTO';
import type { OperationLogLine } from '../models/OperationLogLine';
import type { StreamTicketDTO } from '../models/StreamTicketDTO';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class OperationsService {
    /**
     * Cancel operation.
     * Asks a queued or running operation to stop, killing the compose run it is in the middle of. Returns 202: cancellation is a request, and the operation reports Canceled once the worker gets there; a queued one ends right away. With force=true the operation ends now and frees its stacks even if its handler does not react. Read the stack afterwards - whatever Docker already did stays done.
     * @param id
     * @param force
     * @returns OperationDTO Cancellation was requested.
     * @throws ApiError
     */
    public static cancelOperation(
        id: string,
        force?: boolean,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'DELETE',
            url: '/api/operations/{id}',
            path: {
                'id': id,
            },
            query: {
                'force': force,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `This server has no record of that operation.`,
                409: `The operation has already finished.`,
            },
        });
    }
    /**
     * Get operation.
     * Returns the current state of a queued or finished operation. Finished operations are also read from the stored history, so they stay readable after a restart.
     * @param id
     * @returns OperationDTO The operation.
     * @throws ApiError
     */
    public static getOperation(
        id: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/operations/{id}',
            path: {
                'id': id,
            },
            errors: {
                400: `Route parameter id is invalid.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `There is no record of that operation.`,
            },
        });
    }
    /**
     * Create an event stream ticket.
     * Issues a single-use ticket, valid for one minute, that authorises one connection to the operation event stream. Needed because the browser's EventSource cannot send an Authorization header.
     * @returns StreamTicketDTO The ticket.
     * @throws ApiError
     */
    public static createStreamTicket(): CancelablePromise<StreamTicketDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/operations/stream-ticket',
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `Too many outstanding tickets.`,
            },
        });
    }
    /**
     * List operations.
     * Lists queued, running and recently finished operations, newest first. Finished operations are dropped after a few minutes, so this is a progress view, not a history.
     * @param activeOnly
     * @param projectName
     * @returns OperationDTO The operations.
     * @throws ApiError
     */
    public static getAllOperations(
        activeOnly: boolean,
        projectName?: string | null,
    ): CancelablePromise<Array<OperationDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/operations',
            query: {
                'projectName': projectName,
                'activeOnly': activeOnly,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
    /**
     * Get operation output.
     * Returns the lines an operation has written so far, oldest first. This is the same content the event stream pushes, so a client opening a stack after a deployment started still sees the whole transcript. Very long transcripts are trimmed from the front.
     * @param id
     * @param afterIndex
     * @returns OperationLogLine The captured lines.
     * @throws ApiError
     */
    public static getOperationLog(
        id: string,
        afterIndex: number,
    ): CancelablePromise<Array<OperationLogLine>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/operations/{id}/log',
            path: {
                'id': id,
            },
            query: {
                'afterIndex': afterIndex,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `This server has no record of that operation.`,
            },
        });
    }
    /**
     * Release interrupted operation.
     * Unlocks the stack of an operation that was interrupted by a restart and tells the lifecycle hooks that its deployments failed. Check the stack first: nothing was retried or rolled back. To finish the deployment instead, retry it.
     * @param id
     * @returns OperationDTO The stack is released.
     * @throws ApiError
     */
    public static releaseOperation(
        id: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/operations/{id}/release',
            path: {
                'id': id,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `This server has no record of that operation.`,
                409: `The operation was not interrupted, or is already released.`,
            },
        });
    }
    /**
     * Retry interrupted operation.
     * Releases an operation that was interrupted by a restart and redeploys the stacks it had started to deploy, under the same transaction id for the lifecycle hooks. Returns the new operation.
     * @param id
     * @returns OperationDTO The retry was accepted. The Location header points at the new operation.
     * @throws ApiError
     */
    public static retryOperation(
        id: string,
    ): CancelablePromise<OperationDTO> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/operations/{id}/retry',
            path: {
                'id': id,
            },
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                404: `This server has no record of that operation.`,
                409: `The operation was not interrupted, is already released, or left nothing to retry.`,
            },
        });
    }
    /**
     * Stream operation events.
     * Server-Sent Events stream of operation state changes. Requires a ticket from operations/stream-ticket. Sends a hello event on connect, an operation event per state change, a log event per captured output line, and a comment heartbeat every 15 seconds. Reconnects may send Last-Event-ID, or the lastEventId query parameter, to replay what they missed; when the replay cannot be completed the hello event reports resync.
     * @param ticket
     * @param projectName
     * @param operationId
     * @param lastEventId
     * @returns any The event stream.
     * @throws ApiError
     */
    public static streamOperations(
        ticket?: string | null,
        projectName?: string | null,
        operationId?: string | null,
        lastEventId?: number | null,
    ): CancelablePromise<any> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/operations/stream',
            query: {
                'ticket': ticket,
                'projectName': projectName,
                'operationId': operationId,
                'lastEventId': lastEventId,
            },
            errors: {
                401: `The ticket is missing, expired or already used.`,
                403: `Forbidden`,
            },
        });
    }
}
