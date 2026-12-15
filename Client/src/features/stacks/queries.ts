// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { queryOptions, type QueryClient } from "@tanstack/react-query";
import {
  ContainerState,
  StackStatus,
  StacksService,
  type StackDTO,
  type StackDetailsDTO,
} from "@/api/orchestrator";
import { isTransitioning } from "./stackStatus";

export const stacksQueryKeys = {
  all: ["stacks"] as const,
  detail: (projectName: string) => ["stacks", projectName] as const,
  containers: (projectName: string) =>
    ["stacks", projectName, "containers"] as const,
};

/**
 * How often to re-read while a stack is still settling.
 *
 * A backstop, not the mechanism: the server pushes both its own operations and the changes
 * Docker makes on its own, so this only has to cover a stream that is down or blocked by a
 * proxy. It used to be the only way a healthcheck turning green ever reached the UI.
 */
const SETTLING_POLL_MS = 5000;

/**
 * Polls only while something is actually in motion, and stops as soon as everything has
 * settled.
 *
 * `isTransitioning` decides what counts, so this list cannot drift from the one the action
 * guards and the status chip use.
 */
function settlingInterval(stacks?: StackDTO | StackDTO[]): number | false {
  const settling = Array.isArray(stacks)
    ? stacks.some((stack) => isTransitioning(stack.status))
    : isTransitioning(stacks?.status);

  return settling ? SETTLING_POLL_MS : false;
}

export const stacksQueryOptions = queryOptions({
  queryKey: stacksQueryKeys.all,
  queryFn: () => StacksService.getAllStacks(),
  refetchInterval: (query) => settlingInterval(query.state.data),
  refetchOnWindowFocus: true,
});


export const stackQueryOptions = (projectName: string) =>
  queryOptions({
    queryKey: stacksQueryKeys.detail(projectName),
    queryFn: () => StacksService.getStack(projectName),
    enabled: !!projectName,
    refetchInterval: (query) => settlingInterval(query.state.data),
    refetchOnWindowFocus: true,
  });

/**
 * Puts a stack into a transient state in the cache, without waiting for the server.
 *
 * Every mutating action is queued, so this is what makes the chip say "Deleting" or
 * "Updating" on the click that confirmed it rather than on the next poll. It claims nothing
 * about the outcome: the following fetch replaces it with whatever state Docker reports, so a
 * failed action shows up as the failure it is.
 */
export function markStackStatus(
  queryClient: QueryClient,
  projectName: string,
  status: StackStatus,
): void {
  queryClient.setQueryData<StackDTO[]>(stacksQueryKeys.all, (stacks) =>
    stacks?.map((stack) =>
      stack.dockerProjectName === projectName ? { ...stack, status } : stack,
    ),
  );

  queryClient.setQueryData<StackDetailsDTO>(
    stacksQueryKeys.detail(projectName),
    (stack) => (stack ? { ...stack, status } : stack),
  );
}

export const containersQueryOptions = (projectName: string, enabled = true) =>
  queryOptions({
    queryKey: stacksQueryKeys.containers(projectName),
    queryFn: () => StacksService.listStackContainersEndpoint(projectName),
    enabled: !!projectName && enabled,
    // The container list carries the same health signal, so it has to keep up with the
    // stack view rather than showing a state the header already moved on from.
    refetchInterval: (query) =>
      query.state.data?.some((c) => c.state === ContainerState.STARTING)
        ? SETTLING_POLL_MS
        : false,
  });
