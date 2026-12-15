// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ContainerState } from "@/api/orchestrator";

/**
 * States in which the container process is up.
 *
 * Health is folded into the state, so a container with a healthcheck reports `Healthy`,
 * `Unhealthy` or `Starting` and never `Running` — which is why asking for `Running` alone is
 * wrong, and why the actions used to offer "start" on a container that was plainly up.
 *
 * `Restarting` counts as up on purpose: a container in a crash loop is the one you most want
 * to be able to stop.
 */
const UP: ContainerState[] = [
  ContainerState.RUNNING,
  ContainerState.HEALTHY,
  ContainerState.UNHEALTHY,
  ContainerState.STARTING,
  ContainerState.RESTARTING,
];

export function isContainerUp(state?: ContainerState): boolean {
  return !!state && UP.includes(state);
}
