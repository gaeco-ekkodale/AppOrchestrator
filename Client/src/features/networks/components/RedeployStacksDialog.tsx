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
import {
  Alert,
  Box,
  Button,
  Checkbox,
  CircularProgress,
  Dialog,
  DialogActions,
  Divider,
  DialogContent,
  DialogContentText,
  DialogTitle,
  FormControlLabel,
  List,
  ListItem,
  ListItemIcon,
  ListItemText,
  Typography,
} from "@mui/material";
import { StackStatus, type AffectedStackDTO } from "@/api/orchestrator";
import { StackStatusChip } from "@/features/stacks/components/StackStatusChip";
import { useRedeployStacks } from "../hooks/useRedeployStacks";

/** Whether a redeploy would re-apply a running stack rather than start a stopped one. */
function isUp(status?: StackStatus): boolean {
  return (
    status === StackStatus.RUNNING ||
    status === StackStatus.HEALTHY ||
    status === StackStatus.UNHEALTHY ||
    status === StackStatus.PARTIAL ||
    status === StackStatus.STARTING
  );
}

interface Props {
  networkName: string;
  stacks: AffectedStackDTO[];
  open: boolean;
  onClose: () => void;
}

/**
 * Offered right after the shared variables are saved, because that is the moment the user
 * knows what they changed and why.
 *
 * A prompt rather than something automatic: a redeploy recreates containers, and nobody wants
 * their production environment restarted because a typo in a variable was corrected. Stopped
 * stacks start out unticked for the same reason - <code>compose up</code> would start them.
 */
export function RedeployStacksDialog({ networkName, stacks, open, onClose }: Props) {
  const redeploy = useRedeployStacks(networkName);

  const [selected, setSelected] = useState<string[]>(() =>
    stacks.filter((stack) => isUp(stack.status)).map((stack) => stack.dockerProjectName!),
  );
  const [stripEnv, setStripEnv] = useState(false);

  const hasStopped = stacks.some((stack) => !isUp(stack.status));
  const includeStopped = stacks.some(
    (stack) => !isUp(stack.status) && selected.includes(stack.dockerProjectName!),
  );

  const allSelected = stacks.length > 0 && selected.length === stacks.length;

  const toggleAll = () =>
    setSelected(allSelected ? [] : stacks.map((stack) => stack.dockerProjectName!));

  const toggle = (projectName: string) =>
    setSelected((current) =>
      current.includes(projectName)
        ? current.filter((name) => name !== projectName)
        : [...current, projectName],
    );

  const start = () =>
    redeploy.mutate(
      {
        dockerProjectNames: selected,
        includeStopped,
        stripSharedVariablesFromEnv: stripEnv,
      },
      { onSuccess: onClose },
    );

  return (
    <Dialog open={open} onClose={redeploy.isPending ? undefined : onClose} maxWidth="sm" fullWidth>
      <DialogTitle>Apply the new variables?</DialogTitle>

      <DialogContent>
        <DialogContentText component="div" sx={{ mb: 2 }}>
          The variables are saved, but running containers keep the values they were started
          with. These stacks pick up the change when they are redeployed.
        </DialogContentText>

        <List dense disablePadding>
          {/* Changing a shared variable usually means every stack should pick it up, so
              reaching that state must not cost one click per stack. */}
          <ListItem disablePadding>
            <ListItemIcon sx={{ minWidth: 40 }}>
              <Checkbox
                edge="start"
                size="small"
                disabled={redeploy.isPending}
                checked={allSelected}
                indeterminate={selected.length > 0 && !allSelected}
                onChange={toggleAll}
                slotProps={{ input: { "aria-label": "Select every stack" } }}
              />
            </ListItemIcon>
            <ListItemText
              primary={
                <Typography variant="body2" sx={{
                  fontWeight: "medium"
                }}>
                  {allSelected ? "None" : "All"}
                </Typography>
              }
            />
          </ListItem>

          <Divider sx={{ my: 0.5 }} />

          {stacks.map((stack) => (
            <ListItem key={stack.dockerProjectName} disablePadding>
              <ListItemIcon sx={{ minWidth: 40 }}>
                <Checkbox
                  edge="start"
                  size="small"
                  disabled={redeploy.isPending}
                  checked={selected.includes(stack.dockerProjectName!)}
                  onChange={() => toggle(stack.dockerProjectName!)}
                />
              </ListItemIcon>

              <ListItemText
                primary={
                  <Box sx={{ display: "flex", alignItems: "center", gap: 1, flexWrap: "wrap" }}>
                    <Typography variant="body2">{stack.stackName}</Typography>
                    <StackStatusChip status={stack.status} />
                  </Box>
                }
                secondary={
                  stack.lastDeployedAt
                    ? `Last deployed ${new Date(stack.lastDeployedAt).toLocaleString("de-DE")}`
                    : "Never deployed by this orchestrator"
                }
              />
            </ListItem>
          ))}
        </List>

        {hasStopped && (
          <Alert severity="info" sx={{ mt: 2 }}>
            Stopped stacks are unticked: redeploying one would also start it.
          </Alert>
        )}

        <FormControlLabel
          sx={{ mt: 2 }}
          control={
            <Checkbox
              size="small"
              checked={stripEnv}
              disabled={redeploy.isPending}
              onChange={(event) => setStripEnv(event.target.checked)}
            />
          }
          label={
            <Box>
              <Typography variant="body2">Clean up copies in each stack&apos;s .env</Typography>
              <Typography variant="caption" sx={{
                color: "text.secondary"
              }}>
                Older versions wrote these variables into every stack, where they went stale.
                Only entries whose value still matches are removed — a stack that overrides one
                keeps its own.
              </Typography>
            </Box>
          }
        />

        {redeploy.isPending && (
          <Alert severity="warning" sx={{ mt: 2 }}>
            Containers are being recreated. Each stack is briefly unavailable.
          </Alert>
        )}
      </DialogContent>

      <DialogActions>
        <Button onClick={onClose} disabled={redeploy.isPending}>
          Later
        </Button>
        <Button
          variant="contained"
          disabled={selected.length === 0 || redeploy.isPending}
          startIcon={redeploy.isPending ? <CircularProgress size={16} color="inherit" /> : null}
          onClick={start}
        >
          Redeploy {selected.length}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

/** The stacks a redeploy would actually change anything for. */
export function driftedStacks(stacks: AffectedStackDTO[] | undefined): AffectedStackDTO[] {
  return (stacks ?? []).filter((stack) => stack.isDrifted);
}
