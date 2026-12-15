// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useQuery } from "@tanstack/react-query";
import { authenticatedFetch } from "@/features/shared/authenticatedFetch";

/**
 * Loads a registry file as text through the Orchestrator proxy, which supplies the API key.
 * Used for readmes and for previewing package files before deployment.
 */
export function useTextFile(url: string | null | undefined, enabled = true) {
  return useQuery({
    queryKey: ["registryTextFile", url],
    queryFn: async () => (await authenticatedFetch(url!)).text(),
    enabled: !!url && enabled,
    staleTime: 5 * 60 * 1000,
  });
}
