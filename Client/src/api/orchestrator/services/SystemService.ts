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
import type { SystemWarningDTO } from '../models/SystemWarningDTO';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class SystemService {
    /**
     * List system warnings.
     * Problems of the host the orchestrator runs on that every operator should see, e.g. a Docker Engine older than the supported minimum.
     * @returns SystemWarningDTO The current warnings; empty when there are none.
     * @throws ApiError
     */
    public static getSystemWarnings(): CancelablePromise<Array<SystemWarningDTO>> {
        return __request(OpenAPI, {
            method: 'GET',
            url: '/api/system/warnings',
            errors: {
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
            },
        });
    }
}
