// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { queryOptions } from "@tanstack/react-query";
import { OperationsService } from "@/api/orchestrator";
import { BACKSTOP_POLL_INTERVAL_MS } from "./awaitOperation";

export const operationQueryKeys = {
  detail: (operationId: string) => ["operations", operationId] as const,
};

/**
 * One operation, as it stands.
 *
 * The event stream writes every state change straight into this cache entry, so the interval
 * here is only the safety net for a stream that is down or blocked by a proxy — the same
 * split `waitForOperation` uses. Polling it at stream speed would defeat the point of having
 * a stream at all.
 */
export const operationQueryOptions = (operationId: string) =>
  queryOptions({
    queryKey: operationQueryKeys.detail(operationId),
    queryFn: () => OperationsService.getOperation(operationId),
    refetchInterval: (query) =>
      query.state.data?.finishedAt ? false : BACKSTOP_POLL_INTERVAL_MS,
    retry: false,
  });
