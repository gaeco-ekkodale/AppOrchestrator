// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { EnvironmentVariableInput, NetworkDTO } from "@/api/orchestrator";

export interface NetworkSharedVariable {
  key: string;
  /** Empty for a stored secret: the server never returns its value. */
  value: string;
  /** Stored encrypted and never returned by the server. */
  isSecret?: boolean;
  /** A secret the server already has; left empty, it keeps its value. */
  stored?: boolean;
}

/** Last one wins per name, the same way the server resolves a repeated name. */
export function getSharedVariablesForNetwork(
  network?: Pick<NetworkDTO, "environmentVariables"> | null,
): NetworkSharedVariable[] {
  const byName = new Map<string, NetworkSharedVariable>();
  for (const entry of network?.environmentVariables ?? []) {
    const key = (entry.name ?? "").trim();
    if (!key) continue;
    byName.set(key, {
      key,
      value: entry.value ?? "",
      isSecret: !!entry.isSecret,
      stored: !!entry.isSecret,
    });
  }
  return [...byName.values()];
}

/**
 * The names whose value the environment provides. An empty plain variable provides nothing:
 * the server does not count it either, and the stack's own value is used.
 */
export function providedSharedNames(variables: NetworkSharedVariable[]): Set<string> {
  return new Set(variables.filter((v) => v.isSecret || v.value !== "").map((v) => v.key));
}

/** The update payload. A stored secret left empty is sent without value, which keeps it. */
export function toNetworkEnvironmentVariables(
  entries: NetworkSharedVariable[],
): EnvironmentVariableInput[] {
  return entries
    .filter(({ key }) => key.trim())
    .map(({ key, value, isSecret, stored }) => ({
      name: key.trim(),
      value: isSecret && stored && value === "" ? null : value,
      isSecret: !!isSecret,
    }));
}
