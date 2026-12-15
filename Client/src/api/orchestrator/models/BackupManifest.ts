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
import type { BackupDataEntry } from './BackupDataEntry';
import type { BackupReason } from './BackupReason';
export type BackupManifest = {
    formatVersion?: number;
    id: string;
    createdAt: string;
    createdBy?: string | null;
    reason: BackupReason;
    projectName: string;
    stackName: string;
    kind: string;
    networkName?: string | null;
    registryUrl?: string | null;
    packageId?: string | null;
    packageVersion?: string | null;
    revisionNumber?: number | null;
    data: Array<BackupDataEntry>;
    valuesSha256: string;
    secretNames: Array<string>;
    sharedVariableNames: Array<string>;
    notBackedUp: Array<string>;
    setId?: string | null;
};

