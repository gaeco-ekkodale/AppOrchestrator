// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useState } from "react";
import { ApiError, OperationLogLine, OperationsService } from "@/api/orchestrator";
import { useOperationStream } from "./OperationStreamContext";

interface OperationLog {
  lines: OperationLogLine[];
  /** True until the transcript written before this component mounted has been loaded. */
  loading: boolean;
  /** The server no longer knows this operation, so its output is gone. */
  expired: boolean;
}

/**
 * The output of one operation: what it wrote before we started watching, plus everything
 * from here on.
 *
 * Both halves are needed. Opening a stack that is already deploying has to show the lines
 * that scrolled past before the page existed, and a deployment watched from the start has to
 * keep growing without refetching.
 */
export function useOperationLog(operationId?: string | null): OperationLog {
  const { subscribeToLog } = useOperationStream();
  const [lines, setLines] = useState<OperationLogLine[]>([]);
  const [loading, setLoading] = useState(!!operationId);
  const [expired, setExpired] = useState(false);
  const [tracked, setTracked] = useState(operationId);

  // Discard the previous transcript as the id changes, during render rather than from an
  // effect - otherwise the old operation's output shows for one frame under the new one.
  if (tracked !== operationId) {
    setTracked(operationId);
    setLines([]);
    setExpired(false);
    setLoading(!!operationId);
  }

  useEffect(() => {
    if (!operationId) return;

    let active = true;

    // Subscribe before fetching, so a line written in between is not lost. Duplicates are
    // then possible, which is why append merges on index rather than concatenating blindly.
    const unsubscribe = subscribeToLog(operationId, (line) => {
      if (active) setLines((prev) => append(prev, line));
    });

    OperationsService.getOperationLog(operationId, -1)
      .then((history) => {
        if (!active) return;
        setLines((prev) => merge(prev, history));
      })
      .catch((err: unknown) => {
        if (active && err instanceof ApiError && err.status === 404) setExpired(true);
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
      unsubscribe();
    };
  }, [operationId, subscribeToLog]);

  return { lines, loading, expired };
}

/** Inserts a line at its index, ignoring one that is already there. */
function append(lines: OperationLogLine[], line: OperationLogLine): OperationLogLine[] {
  const last = lines[lines.length - 1];

  // The common case by far: the stream delivers in order, so the line belongs at the end and
  // neither a scan nor a sort is needed.
  if (!last || (last.index ?? 0) < (line.index ?? 0)) return [...lines, line];

  return merge(lines, [line]);
}

/**
 * Folds a batch of lines in, dropping the ones already present.
 *
 * One pass and one sort for the whole batch: the fetched history can be a couple of thousand
 * lines, and scanning plus re-sorting per line made that quadratic right as the dialog opens.
 */
function merge(lines: OperationLogLine[], incoming: OperationLogLine[]): OperationLogLine[] {
  const known = new Set(lines.map((line) => line.index));
  const added = incoming.filter((line) => !known.has(line.index));

  if (added.length === 0) return lines;

  return [...lines, ...added].sort((a, b) => (a.index ?? 0) - (b.index ?? 0));
}
