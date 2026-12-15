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
export enum OperationKind {
    CREATE_STACK = 'CreateStack',
    CREATE_CUSTOM_STACK = 'CreateCustomStack',
    CLONE_STACK = 'CloneStack',
    UPDATE_STACK = 'UpdateStack',
    UPDATE_STACK_COMPOSE = 'UpdateStackCompose',
    DELETE_STACK = 'DeleteStack',
    DELETE_STACK_VOLUMES = 'DeleteStackVolumes',
    START_STACK = 'StartStack',
    STOP_STACK = 'StopStack',
    RESTART_STACK = 'RestartStack',
    REDEPLOY_STACK = 'RedeployStack',
    BACKUP_STACK = 'BackupStack',
    RESTORE_STACK = 'RestoreStack',
    RESTORE_STACK_AS_NEW = 'RestoreStackAsNew',
    EXPORT_BACKUP = 'ExportBackup',
    BACKUP_ENVIRONMENT = 'BackupEnvironment',
    RESTORE_ENVIRONMENT = 'RestoreEnvironment',
    RENAME_STACK = 'RenameStack',
    APPLY_BLUEPRINT = 'ApplyBlueprint',
    RENEW_CREDENTIALS = 'RenewCredentials',
    RESUME_DEPLOYMENT = 'ResumeDeployment',
}
