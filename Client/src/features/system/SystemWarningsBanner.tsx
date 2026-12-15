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
import { Alert, AlertTitle, Box } from "@mui/material";
import { SystemService } from "@/api/orchestrator";

/** Problems of the host the orchestrator runs on, e.g. a Docker Engine that is too old. */
export function SystemWarningsBanner() {
  const { data: warnings } = useQuery({
    queryKey: ["system", "warnings"],
    queryFn: () => SystemService.getSystemWarnings(),
    refetchInterval: 5 * 60 * 1000,
  });

  if (!warnings?.length) return null;

  return (
    <Box sx={{ px: 2, pt: 1 }}>
      {warnings.map((warning) => (
        <Alert key={warning.key} severity="warning" sx={{ mb: 1 }}>
          <AlertTitle>Hinweis zum Server</AlertTitle>
          {warning.message}
        </Alert>
      ))}
    </Box>
  );
}
