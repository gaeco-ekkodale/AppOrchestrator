// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { OperationDTO } from "@/api/orchestrator";

/**
 * The toast for an operation that succeeded: a warning when it carries one, e.g. a plugin host
 * sync that is still pending.
 */
export function successToast(
  message: string,
  operation?: OperationDTO,
): [string, "success" | "warning"] {
  const warnings = operation?.warnings ?? [];
  return warnings.length > 0
    ? [`${message}, mit Hinweis: ${warnings.join(" ")}`, "warning"]
    : [message, "success"];
}
