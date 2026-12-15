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
import type { OperationKind } from './OperationKind';
import type { OperationState } from './OperationState';
import type { StackDTO } from './StackDTO';
export type OperationDTO = {
    id?: string;
    kind?: OperationKind;
    state?: OperationState;
    projectName?: string;
    stackName?: string | null;
    step?: string | null;
    enqueuedAt?: string;
    startedAt?: string | null;
    finishedAt?: string | null;
    error?: string | null;
    requestedBy?: string | null;
    alsoClaimed?: Array<string>;
    releasedAt?: string | null;
    cancelRequestedAt?: string | null;
    warnings?: Array<string>;
    result?: StackDTO | null;
    serverInstanceId?: string;
};

