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
import type { OperationDTO } from './OperationDTO';
import type { StackSource } from './StackSource';
import type { StackStatus } from './StackStatus';
export type StackDTO = {
    stackName?: string;
    dockerProjectName?: string;
    appRegistryId?: string | null;
    appRegistryName?: string | null;
    networkName?: string | null;
    packageId?: string | null;
    packageVersion?: string | null;
    isProtected?: boolean;
    status?: StackStatus;
    source?: StackSource;
    containerCount?: number;
    runningContainerCount?: number;
    activeOperationId?: string | null;
    lastOperationId?: string | null;
    lastOperationWarnings?: Array<string>;
    blockingOperation?: OperationDTO | null;
    createdAt?: string | null;
    updatedAt?: string | null;
};

