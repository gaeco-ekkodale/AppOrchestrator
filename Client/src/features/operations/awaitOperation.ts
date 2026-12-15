// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ApiError, OperationDTO, OperationState, OperationsService } from "@/api/orchestrator";

/** How often the operation is polled when polling is the only signal. */
const DEFAULT_POLL_INTERVAL_MS = 1000;

/**
 * How often to poll when the event stream is also watching.
 *
 * Slow on purpose: the stream reports a change within milliseconds, so this only has to catch
 * the case where it never arrives.
 */
export const BACKSTOP_POLL_INTERVAL_MS = 8000;

/** Upper bound on waiting, slightly above the server-side compose timeout. */
const MAX_WAIT_MS = 11 * 60 * 1000;

/** An operation that ran and failed. Carries the server's own message. */
export class OperationFailedError extends Error {
  constructor(public readonly operation: OperationDTO) {
    super(operation.error ?? "The operation failed.");
    this.name = "OperationFailedError";
  }
}

/**
 * An operation the server no longer knows about. Operations live in memory only, so a
 * restart erases them — the work may well have completed. The caller should re-read the
 * live stack state rather than assume either outcome.
 */
export class OperationLostError extends Error {
  constructor() {
    super(
      "The server lost track of this operation, most likely because it restarted. " +
        "Check the stack state to see what actually happened.",
    );
    this.name = "OperationLostError";
  }
}

/** Whether the operation has an outcome, i.e. nothing more will happen to it. */
export function isTerminal(state?: OperationState): boolean {
  return (
    state === OperationState.SUCCEEDED ||
    state === OperationState.FAILED ||
    state === OperationState.CANCELED ||
    state === OperationState.INTERRUPTED
  );
}

const delay = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * Waits for a queued operation to finish.
 *
 * Endpoints answer 202 before the Docker work starts, so the UI has to follow the operation
 * to know whether it worked. Polling is the fallback path and works through any proxy; a
 * pushed stream can replace it later without changing callers.
 *
 * @param operationId The operation to follow.
 * @param intervalMs How often to poll. Raise it when the event stream is also watching and
 *   polling is only the safety net.
 * @throws OperationFailedError when the operation finished with an error or was aborted.
 * @throws OperationLostError when the server no longer has a record of it.
 */
export async function awaitOperation(
  operationId: string,
  intervalMs: number = DEFAULT_POLL_INTERVAL_MS,
): Promise<OperationDTO> {
  const deadline = Date.now() + MAX_WAIT_MS;

  for (;;) {
    let operation: OperationDTO;

    try {
      operation = await OperationsService.getOperation(operationId);
    } catch (err: unknown) {
      if (err instanceof ApiError && err.status === 404) throw new OperationLostError();
      throw err;
    }

    if (isTerminal(operation.state)) {
      if (operation.state === OperationState.SUCCEEDED) return operation;
      throw new OperationFailedError(operation);
    }

    if (Date.now() >= deadline) {
      throw new Error(
        "The operation is still running after several minutes. It may still finish — " +
          "check the stack state in a moment.",
      );
    }

    await delay(intervalMs);
  }
}
