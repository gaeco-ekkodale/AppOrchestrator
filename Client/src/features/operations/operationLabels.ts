// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { OperationKind, OperationState } from "@/api/orchestrator";

const KIND_LABELS: Record<OperationKind, string> = {
  [OperationKind.CREATE_STACK]: "Installation",
  [OperationKind.CREATE_CUSTOM_STACK]: "Installation",
  [OperationKind.CLONE_STACK]: "Klonen",
  [OperationKind.UPDATE_STACK]: "Update",
  [OperationKind.UPDATE_STACK_COMPOSE]: "Compose-Änderung",
  [OperationKind.DELETE_STACK]: "Löschen",
  [OperationKind.DELETE_STACK_VOLUMES]: "Volumes löschen",
  [OperationKind.START_STACK]: "Start",
  [OperationKind.STOP_STACK]: "Stopp",
  [OperationKind.RESTART_STACK]: "Neustart",
  [OperationKind.REDEPLOY_STACK]: "Redeploy",
  [OperationKind.BACKUP_STACK]: "Backup",
  [OperationKind.RESTORE_STACK]: "Wiederherstellung",
  [OperationKind.RESTORE_STACK_AS_NEW]: "Wiederherstellung als neuer Stack",
  [OperationKind.EXPORT_BACKUP]: "Backup-Export",
  [OperationKind.BACKUP_ENVIRONMENT]: "Backup der Umgebung",
  [OperationKind.RESTORE_ENVIRONMENT]: "Wiederherstellung der Umgebung",
  [OperationKind.RENAME_STACK]: "Umbenennen",
  [OperationKind.APPLY_BLUEPRINT]: "Projekt-Deployment",
  [OperationKind.RENEW_CREDENTIALS]: "Secret erneuern",
  [OperationKind.RESUME_DEPLOYMENT]: "Wiederholte Bereitstellung",
};

const STATE_LABELS: Record<OperationState, string> = {
  [OperationState.QUEUED]: "wartet",
  [OperationState.RUNNING]: "läuft",
  [OperationState.SUCCEEDED]: "erfolgreich",
  [OperationState.FAILED]: "fehlgeschlagen",
  [OperationState.CANCELED]: "abgebrochen",
  [OperationState.INTERRUPTED]: "unterbrochen",
};

export function operationKindLabel(kind?: OperationKind): string {
  return kind ? (KIND_LABELS[kind] ?? kind) : "Aktion";
}

export function operationStateLabel(state?: OperationState): string {
  return state ? (STATE_LABELS[state] ?? state) : "";
}

/** Kinds that deploy a stack and can therefore be retried after an interruption. */
export function canRetryAfterInterruption(kind?: OperationKind): boolean {
  return (
    kind === OperationKind.CREATE_STACK ||
    kind === OperationKind.CREATE_CUSTOM_STACK ||
    kind === OperationKind.UPDATE_STACK ||
    kind === OperationKind.UPDATE_STACK_COMPOSE ||
    kind === OperationKind.REDEPLOY_STACK ||
    kind === OperationKind.RESTART_STACK ||
    kind === OperationKind.RENEW_CREDENTIALS ||
    kind === OperationKind.APPLY_BLUEPRINT ||
    kind === OperationKind.RESUME_DEPLOYMENT
  );
}
