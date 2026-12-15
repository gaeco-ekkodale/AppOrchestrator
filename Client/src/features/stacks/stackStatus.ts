// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {type StackDTO, StackSource, StackStatus} from "@/api/orchestrator";

/**
 * Which lifecycle action a stack currently accepts.
 *
 * The API serialises StackStatus as a string ("Running"), so the status must be compared
 * against the enum — comparing it to the numeric enum positions silently matches nothing.
 */

/** Everything the guards below need to decide. */
export type StackActionTarget = Pick<StackDTO, "status" | "activeOperationId" | "blockingOperation">;

/**
 * Whether an operation holds this stack right now: one that runs, or one a restart
 * interrupted that waits to be released.
 *
 * This — not the status — is what blocks an action: the API admits one operation per stack
 * and answers a second one with 409. A stack can equally sit in `Starting` with nothing
 * running at all: a healthcheck still inside its start period, or a container stuck in a
 * restart loop. Stopping or deleting it is then exactly what is called for, so the guards
 * ask about the operation and leave the status to describe what Docker is doing.
 */
export function hasRunningOperation(stack: StackActionTarget): boolean {
  return !!stack.activeOperationId || !!stack.blockingOperation;
}

/** Statuses in which the stack is mid-operation and must not be touched. */
export function isTransitioning(status?: StackStatus): boolean {
  return (
    status === StackStatus.INSTALLING ||
    status === StackStatus.UPDATING ||
    status === StackStatus.STARTING ||
    status === StackStatus.STOPPING ||
    status === StackStatus.DELETING
  );
}

/**
 * Running or partially running — i.e. at least one container is up.
 * Unhealthy counts as running: the containers are up, they just fail their healthcheck,
 * so offering "start" would be wrong.
 */
export function isRunning(status?: StackStatus): boolean {
  return (
    status === StackStatus.RUNNING ||
    status === StackStatus.HEALTHY ||
    status === StackStatus.PARTIAL ||
    status === StackStatus.UNHEALTHY
  );
}

export function canStart(stack: StackActionTarget): boolean {
  return (
    !hasRunningOperation(stack) &&
    !isRunning(stack.status) &&
    // Already on its way up — starting it again would do nothing.
    stack.status !== StackStatus.STARTING
  );
}

/**
 * Stopping is available in every state while no operation holds the stack: a container that
 * crashes and restarts forever never leaves `Starting` on its own, and one left in `created`
 * by a broken deploy shows as `Error`. Only a stopped stack has nothing to stop.
 */
export function canStop(stack: StackActionTarget): boolean {
  return !hasRunningOperation(stack) && stack.status !== StackStatus.STOPPED;
}

/** A restart needs something that was up: not for a stack without containers or one that died. */
export function canRestart(stack: StackActionTarget): boolean {
  return (
    canStop(stack) &&
    stack.status !== StackStatus.UNKNOWN &&
    stack.status !== StackStatus.ERROR
  );
}

/** Update, clone and delete are blocked only while an operation of ours is running. */
export function canMutate(stack: StackActionTarget): boolean {
  return !hasRunningOperation(stack);
}

/** External stacks aren't managed by us, so their volumes stay untouched. */
export function canDeleteVolumes(
  stack: StackActionTarget & Pick<StackDTO, "source">,
): boolean {
  return canMutate(stack) && stack.source !== StackSource.EXTERNAL;
}
