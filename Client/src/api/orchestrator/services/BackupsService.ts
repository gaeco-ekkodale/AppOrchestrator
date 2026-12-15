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
import type { ImportedBackup } from '../models/ImportedBackup';
import type { CancelablePromise } from '../core/CancelablePromise';
import { OpenAPI } from '../core/OpenAPI';
import { request as __request } from '../core/request';
export class BackupsService {
    /**
     * Import a backup export.
     * Send the export file as the raw request body. Every path is checked and every backup verified before anything is stored. Afterwards restore it with restore-as.
     * @returns ImportedBackup What was imported.
     * @throws ApiError
     */
    public static importBackup(): CancelablePromise<ImportedBackup> {
        return __request(OpenAPI, {
            method: 'POST',
            url: '/api/backups/import',
            errors: {
                400: `The file is not a valid export, or the password is wrong.`,
                401: `The caller is not authenticated.`,
                403: `Forbidden`,
                409: `A backup in the export already exists here.`,
            },
        });
    }
}
