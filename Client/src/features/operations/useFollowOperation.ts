// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback } from "react";
import type { OperationDTO } from "@/api/orchestrator";
import { useOperationStream } from "./OperationStreamContext";

/**
 * Runs a queued call to completion.
 *
 * Endpoints answer 202 as soon as the work is accepted, so anything that cares about the
 * outcome — a toast, a progress counter, the next step of a deployment — has to follow the
 * operation itself. One implementation rather than one per caller: they were already
 * disagreeing about what an accepted response without an operation id means, and a timeout or
 * a retry added later has to reach all of them.
 *
 * Resolves with the finished operation, or with the accepted response when there is nothing
 * to follow. Rejects with the server's own message when the operation failed.
 */
export function useFollowOperation() {
  const { waitForOperation } = useOperationStream();

  return useCallback(
    async (start: Promise<OperationDTO>): Promise<OperationDTO> => {
      const accepted = await start;
      return accepted.id ? await waitForOperation(accepted.id) : accepted;
    },
    [waitForOperation],
  );
}
