// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState } from "react";
import { Box, Chip, Tooltip } from "@mui/material";
import CircleIcon from "@mui/icons-material/Circle";
import WarningAmberIcon from "@mui/icons-material/WarningAmber";
import { StackStatus } from "@/api/orchestrator";
import { isTransitioning } from "../stackStatus";
import { OperationLogDialog } from "@/features/operations/components/OperationLogDialog";

const STATUS_LABELS: Record<StackStatus, string> = {
  [StackStatus.UNKNOWN]: "Unknown",
  [StackStatus.INSTALLING]: "Installing",
  [StackStatus.HEALTHY]: "Healthy",
  [StackStatus.RUNNING]: "Running",
  [StackStatus.PARTIAL]: "Partial",
  [StackStatus.STOPPED]: "Stopped",
  [StackStatus.UPDATING]: "Updating",
  [StackStatus.FAILED]: "Failed",
  [StackStatus.STARTING]: "Starting",
  [StackStatus.STOPPING]: "Stopping",
  [StackStatus.DELETING]: "Deleting",
  [StackStatus.UNHEALTHY]: "Unhealthy",
  [StackStatus.ERROR]: "Error",
};

const STATUS_COLORS: Record<
  StackStatus,
  "default" | "primary" | "success" | "warning" | "error" | "info"
> = {
  [StackStatus.UNKNOWN]: "default",
  [StackStatus.INSTALLING]: "info",
  [StackStatus.HEALTHY]: "success",
  [StackStatus.RUNNING]: "success",
  [StackStatus.PARTIAL]: "warning",
  [StackStatus.STOPPED]: "default",
  [StackStatus.UPDATING]: "info",
  [StackStatus.FAILED]: "error",
  [StackStatus.STARTING]: "info",
  [StackStatus.STOPPING]: "info",
  [StackStatus.DELETING]: "info",
  // Containers are up, they just fail their healthcheck — a warning, not an outage.
  [StackStatus.UNHEALTHY]: "warning",
  [StackStatus.ERROR]: "error",
};

interface Props {
  status?: StackStatus;

  /**
   * The operation behind this status, if there is one. Makes the chip clickable and puts the
   * output one click away — which is where it belongs: reachable while something is happening
   * or after it failed, and out of the way the rest of the time.
   */
  operationId?: string | null;

  /** Warnings of the last operation, e.g. a plugin host sync that is still pending. */
  warnings?: string[];
}

export function StackStatusChip({ status, operationId, warnings }: Props) {
  const [logOpen, setLogOpen] = useState(false);
  const s = status ?? StackStatus.UNKNOWN;
  const label = STATUS_LABELS[s] ?? "Unknown";
  const color = STATUS_COLORS[s] ?? "default";
  const transitioning = isTransitioning(s);

  const chip = (
    <Chip
      label={
        transitioning ? (
          <Box sx={{ display: "flex", alignItems: "center", gap: 0.5 }}>
            <CircleIcon
              sx={{
                fontSize: 8,
                "@keyframes pulse": {
                  "0%, 100%": { opacity: 1 },
                  "50%": { opacity: 0.2 },
                },
                animation: "pulse 1.2s ease-in-out infinite",
              }}
            />
            {label}
          </Box>
        ) : (
          label
        )
      }
      color={color}
      size="small"
      variant={transitioning ? "outlined" : "filled"}
      onClick={operationId ? () => setLogOpen(true) : undefined}
      sx={operationId ? { cursor: "pointer" } : undefined}
    />
  );

  const warning = warnings?.length ? (
    <Tooltip title={warnings.join(" ")}>
      <WarningAmberIcon color="warning" fontSize="small" sx={{ ml: 0.5, verticalAlign: "middle" }} />
    </Tooltip>
  ) : null;

  if (!operationId) return <>{chip}{warning}</>;

  return (
    <>
      <Tooltip title="Verlauf anzeigen">{chip}</Tooltip>
      {warning}
      <OperationLogDialog
        operationId={operationId}
        open={logOpen}
        onClose={() => setLogOpen(false)}
      />
    </>
  );
}
