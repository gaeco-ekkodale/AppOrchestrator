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
import type { BackupInterval } from './BackupInterval';
import type { EnvironmentNoticeDTO } from './EnvironmentNoticeDTO';
import type { EnvironmentVariableDTO } from './EnvironmentVariableDTO';
import type { NetworkStackSummary } from './NetworkStackSummary';
export type NetworkDTO = {
    name?: string;
    createdAt?: string;
    updatedAt?: string;
    environmentVariables?: Array<EnvironmentVariableDTO>;
    allowedVersionSuffixes?: Array<string>;
    allowPreReleases?: boolean;
    requireFixedImageTags?: boolean;
    allowDowngrade?: boolean;
    backupInterval?: BackupInterval;
    backupTimeUtc?: string;
    stacks?: Array<NetworkStackSummary>;
    notices?: Array<EnvironmentNoticeDTO>;
};

