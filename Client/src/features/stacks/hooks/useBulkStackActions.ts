// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {useState} from "react";
import {useQueryClient} from "@tanstack/react-query";
import {StackStatus, StacksService, type OperationDTO} from "@/api/orchestrator";
import {useToast} from "@/features/shared/contexts/ToastContext";
import {markStackStatus, stacksQueryKeys} from "@/features/stacks/queries";
import {useFollowOperation} from "@/features/operations/useFollowOperation";
import {getApiErrorMessage} from "@/utils/errorMessages";

export type BulkStackAction = "start" | "stop" | "restart" | "delete" | "deleteVolumes";

export interface BulkProgress {
  action: BulkStackAction;
  /** Number of stacks already finished. */
  done: number;
  total: number;
}

interface ActionDef {
  /** Starts the action. The caller follows the returned operation to completion. */
  run: (id: string) => Promise<OperationDTO>;
  /** "3 stacks were …" */
  doneLabel: string;
  /** Shown while the action is running: "Stopping … 2 / 5" */
  runningLabel: string;
  errorLabel: string;
}

const ACTIONS: Record<BulkStackAction, ActionDef> = {
  start: {
    run: (id) => StacksService.startStack(id),
    doneLabel: "started",
    runningLabel: "Starting",
    errorLabel: "Start failed",
  },
  stop: {
    run: (id) => StacksService.stopStack(id),
    doneLabel: "stopped",
    runningLabel: "Stopping",
    errorLabel: "Stop failed",
  },
  restart: {
    run: (id) => StacksService.restartStack(id),
    doneLabel: "restarted",
    runningLabel: "Restarting",
    errorLabel: "Restart failed",
  },
  delete: {
    run: (id) => StacksService.deleteStack(id),
    doneLabel: "deleted",
    runningLabel: "Deleting",
    errorLabel: "Delete failed",
  },
  deleteVolumes: {
    run: (id) => StacksService.deleteStackVolumes(id),
    doneLabel: "had their volumes deleted",
    runningLabel: "Deleting the volumes of",
    errorLabel: "Deleting the volumes failed",
  },
};

export function bulkActionRunningLabel({action, done, total}: BulkProgress): string {
  return `${ACTIONS[action].runningLabel} … ${done} / ${total}`;
}

function stackCount(n: number): string {
  return n === 1 ? "1 Stack" : `${n} Stacks`;
}

/**
 * Applies one lifecycle action to many stacks, all at once.
 *
 * Every stack is handed to the API immediately and the run then waits for all of them. What
 * keeps this from burying the Docker daemon is no longer the client: each call is accepted as
 * a queued operation, and the server's worker decides how many actually run at a time. So the
 * states flip together, the work is paced where it can be, and nothing waits on the stack
 * before it in the list.
 *
 * A failing stack doesn't abort the run — everything is reported in a single summary toast.
 */
export function useBulkStackActions() {
  const {showToast} = useToast();
  const queryClient = useQueryClient();
  const follow = useFollowOperation();
  const [progress, setProgress] = useState<BulkProgress | null>(null);

  const run = async (action: BulkStackAction, ids: string[]) => {
    if (progress !== null || ids.length === 0) return;

    const failedIds: string[] = [];
    let firstError: unknown;

    setProgress({action, done: 0, total: ids.length});

    // Same as a single delete: the chips say so right away, not once Docker is done.
    if (action === "delete")
      ids.forEach((id) => markStackStatus(queryClient, id, StackStatus.DELETING));

    await Promise.all(
      ids.map(async (id) => {
        try {
          await follow(ACTIONS[action].run(id));
        } catch (err) {
          failedIds.push(id);
          firstError ??= err;
        }

        setProgress((prev) => (prev ? {...prev, done: prev.done + 1} : prev));
        queryClient.invalidateQueries({queryKey: stacksQueryKeys.detail(id)});
      }),
    );

    // The list itself is refreshed by the operation events as they arrive; this covers the
    // case where the stream is down, once rather than once per stack.
    queryClient.invalidateQueries({queryKey: stacksQueryKeys.all});
    setProgress(null);

    const {doneLabel, errorLabel} = ACTIONS[action];
    const succeeded = ids.length - failedIds.length;

    if (failedIds.length === 0) {
      showToast(`${stackCount(succeeded)} ${doneLabel}`, "success");
      return;
    }

    const reason = getApiErrorMessage(firstError, errorLabel);
    if (succeeded === 0) {
      showToast(`${errorLabel} (${stackCount(failedIds.length)}): ${reason}`, "error");
      return;
    }

    showToast(
      `${stackCount(succeeded)} ${doneLabel}, ${failedIds.length} failed: ${reason}`,
      "warning",
    );
  };

  return {run, progress, isRunning: progress !== null};
}
