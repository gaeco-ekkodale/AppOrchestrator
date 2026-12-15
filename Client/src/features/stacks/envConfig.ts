// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { EnvEntry } from "./components";

/**
 * The variables a stack is deployed with — its own, and only its own.
 *
 * The environment's shared variables used to be folded in here and sent along, which put a
 * copy of every one of them into the stack's `.env`. That copy then had a life of its own:
 * changing the variable in the environment left the stack running yesterday's value, and
 * nothing in the UI could tell the two apart. The server injects the shared variables into the
 * compose process itself, so there was never anything for the client to merge.
 *
 * Existing stacks still carry those copies. Saving the environment's variables offers a
 * redeploy, and that dialog can clear them out.
 */
export function toEnvConfig(
  entries: EnvEntry[],
): Record<string, string> | undefined {
  return omitEmpty(
    Object.fromEntries(
      entries
        .filter(({ key }) => key.trim())
        .map(({ key, value }) => [key.trim(), value]),
    ),
  );
}

/** The same, for values that are already keyed — a schema form's, say. */
export function omitEmpty(
  values: Record<string, string>,
): Record<string, string> | undefined {
  return Object.keys(values).length > 0 ? values : undefined;
}
