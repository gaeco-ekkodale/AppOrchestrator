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
import { useNavigate } from "react-router-dom";
import { Box, Button, CircularProgress, Tooltip } from "@mui/material";
import PlayArrowIcon from "@mui/icons-material/PlayArrow";
import StopIcon from "@mui/icons-material/Stop";
import RestartAltIcon from "@mui/icons-material/RestartAlt";
import DeleteIcon from "@mui/icons-material/Delete";
import ContentCopyIcon from "@mui/icons-material/ContentCopy";
import StorageIcon from "@mui/icons-material/Storage";
import KeyIcon from "@mui/icons-material/Key";
import { StackDetailsDTO, StackStatus } from "@/api/orchestrator";
import { useStackActions } from "../hooks/useStackActions";
import {
  canMutate,
  canRestart,
  canStart,
  canStop,
  hasRunningOperation,
  isRunning,
} from "../stackStatus";
import { DeleteStackDialog } from "./DeleteStackDialog";
import { DeleteStackVolumesDialog } from "./DeleteStackVolumesDialog";
import { CloneStackDialog } from "./CloneStackDialog";
import { RenewCredentialsDialog } from "./RenewCredentialsDialog";
import { createRoute } from "@/utils/routing";

interface StackActionBarProps {
  stack: StackDetailsDTO;
  isExternal?: boolean;
}

export function StackActionBar({
  stack,
  isExternal = false,
}: StackActionBarProps) {
  const [deleteOpen, setDeleteOpen] = useState(false);
  const [deleteVolumesOpen, setDeleteVolumesOpen] = useState(false);
  const [cloneOpen, setCloneOpen] = useState(false);
  const [renewOpen, setRenewOpen] = useState(false);
  const navigate = useNavigate();

  const id = stack.dockerProjectName!;
  const status = stack.status;
  const {
    startMutation,
    stopMutation,
    restartMutation,
    deleteMutation,
    deleteVolumesMutation,
    cloneMutation,
    renewCredentialsMutation,
    isBusy,
  } = useStackActions(id);

  // An action of ours is running — the API would refuse a second one anyway.
  const operationRunning = hasRunningOperation(stack);
  // The shared helper covers every state in which containers are up — healthy and
  // unhealthy included — so the tooltip stays right as states are added.
  const running = isRunning(status);
  const isStopped = status === StackStatus.STOPPED;

  const startDisabled = isBusy || !canStart(stack);
  const stopDisabled = isBusy || !canStop(stack);
  const restartDisabled = isBusy || !canRestart(stack);
  const mutateDisabled = isBusy || !canMutate(stack);

  const busyTooltip = stack.blockingOperation?.state === "Interrupted"
    ? "Eine unterbrochene Aktion sperrt den Stack (siehe Hinweis oben)"
    : "Eine Aktion läuft gerade (siehe Hinweis oben)";
  const startTooltip = operationRunning
    ? busyTooltip
    : running
      ? "The stack is already running"
      : "Start";
  const stopTooltip = operationRunning
    ? busyTooltip
    : isStopped
      ? "The stack is already stopped"
      : "Stop";
  const restartTooltip = operationRunning
    ? busyTooltip
    : isStopped
      ? "The stack is stopped — start it first"
      : "Restart";

  return (
    <>
      <Box
        sx={{ display: "flex", gap: 1, flexWrap: "wrap", alignItems: "center" }}
      >
        {isBusy && (
          <CircularProgress size={18} thickness={5} sx={{ mr: 0.5 }} />
        )}

        <Tooltip title={startTooltip}>
          <span>
            <Button
              variant={running ? "contained" : "outlined"}
              color="success"
              startIcon={<PlayArrowIcon />}
              onClick={() => startMutation.mutate(id)}
              disabled={startDisabled}
              size="small"
            >
              Start
            </Button>
          </span>
        </Tooltip>

        <Tooltip title={stopTooltip}>
          <span>
            <Button
              variant="outlined"
              color="warning"
              startIcon={<StopIcon />}
              onClick={() => stopMutation.mutate(id)}
              disabled={stopDisabled}
              size="small"
            >
              Stop
            </Button>
          </span>
        </Tooltip>

        <Tooltip title={restartTooltip}>
          <span>
            <Button
              variant="outlined"
              color="info"
              startIcon={<RestartAltIcon />}
              onClick={() => restartMutation.mutate(id)}
              disabled={restartDisabled}
              size="small"
            >
              Restart
            </Button>
          </span>
        </Tooltip>

        {!isExternal && (
          <Tooltip title="Klonen">
            <span>
              <Button
                variant="outlined"
                startIcon={<ContentCopyIcon />}
                onClick={() => setCloneOpen(true)}
                disabled={mutateDisabled}
                size="small"
              >
                Klonen
              </Button>
            </span>
          </Tooltip>
        )}

        {!isExternal && stack.canRenewCredentials && (
          <Tooltip title="Neues Secret vom Plattform-Host holen und die Container damit neu erstellen">
            <span>
              <Button
                variant="outlined"
                startIcon={<KeyIcon />}
                onClick={() => setRenewOpen(true)}
                disabled={mutateDisabled}
                size="small"
              >
                Secret erneuern
              </Button>
            </span>
          </Tooltip>
        )}

        {!isExternal && (
          <Tooltip title="Delete volumes">
            <span>
              <Button
                variant="outlined"
                color="error"
                startIcon={<StorageIcon />}
                onClick={() => setDeleteVolumesOpen(true)}
                disabled={mutateDisabled}
                size="small"
              >
                Delete volumes
              </Button>
            </span>
          </Tooltip>
        )}

        <Tooltip title="Delete">
          <span>
            <Button
              variant="outlined"
              color="error"
              startIcon={<DeleteIcon />}
              onClick={() => setDeleteOpen(true)}
              disabled={mutateDisabled}
              size="small"
            >
              Delete
            </Button>
          </span>
        </Tooltip>
      </Box>

      {/* Dialogs */}
      <DeleteStackVolumesDialog
        open={deleteVolumesOpen}
        stackName={stack.stackName}
        isRunning={running}
        loading={deleteVolumesMutation.isPending}
        onConfirm={() =>
          deleteVolumesMutation.mutate(id, {onSuccess: () => setDeleteVolumesOpen(false)})
        }
        onClose={() => setDeleteVolumesOpen(false)}
      />

      <DeleteStackDialog
        open={deleteOpen}
        stackName={stack.stackName}
        onConfirm={() => {
          // Back to the overview straight away: the stack is listed there with a "Deleting"
          // chip until it is really gone, whereas this page is about to describe something
          // that no longer exists.
          deleteMutation.mutate(id);
          setDeleteOpen(false);
          navigate(createRoute("/stacks"));
        }}
        onClose={() => setDeleteOpen(false)}
      />

      <RenewCredentialsDialog
        open={renewOpen}
        stackName={stack.stackName}
        onConfirm={() => {
          renewCredentialsMutation.mutate(id);
          setRenewOpen(false);
        }}
        onClose={() => setRenewOpen(false)}
      />

      <CloneStackDialog
        open={cloneOpen}
        sourceStackName={stack.stackName}
        sourceNetworkName={stack.networkName}
        loading={cloneMutation.isPending}
        onConfirm={({ newName, networkName }) =>
          cloneMutation.mutate({
            projectName: id,
            newStackName: newName,
            networkName,
          })
        }
        onClose={() => setCloneOpen(false)}
      />
    </>
  );
}
