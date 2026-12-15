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
import { Box, Button, CircularProgress, Typography } from "@mui/material";
import SaveIcon from "@mui/icons-material/Save";
import type { AffectedStackDTO, NetworkDTO } from "@/api/orchestrator";
import { useUpdateNetworkMutation } from "../hooks/useNetworkMutations";
import {
  getSharedVariablesForNetwork,
  toNetworkEnvironmentVariables,
  type NetworkSharedVariable,
} from "../sharedVariables";
import { driftedStacks, RedeployStacksDialog } from "./RedeployStacksDialog";
import { SharedVariablesEditor } from "./SharedVariablesEditor";

interface Props {
  network: NetworkDTO;
}

/**
 * The variables every stack in this environment inherits.
 *
 * Saves only the variables. The update endpoint leaves out fields alone, so this cannot take
 * the version policy with it — which is what lets the two live on separate tabs at all.
 *
 * Saving is only half of it. Running containers keep the environment they were started with,
 * so the server answers with the stacks that are now out of date and the redeploy is offered
 * straight away — while the user still has in mind what they changed and why.
 */
export function SharedVariablesPanel({ network }: Props) {
  // Seeded once, then owned here: this is a form with a Save button, so it must not jump back
  // under the user when a background refetch brings the environment list round again.
  const [entries, setEntries] = useState<NetworkSharedVariable[]>(() =>
    getSharedVariablesForNetwork(network),
  );
  const [outdated, setOutdated] = useState<AffectedStackDTO[]>([]);

  const updateNetwork = useUpdateNetworkMutation((response) => {
    // Only when something actually changed. Offering a redeploy after a save that changed
    // nothing is the kind of prompt people learn to dismiss without reading.
    setOutdated(response.variablesChanged ? driftedStacks(response.affectedStacks) : []);
  }, "Shared variables saved");

  return (
    <Box>
      <Typography
        variant="body2"
        sx={{
          color: "text.secondary",
          mb: 2
        }}>
        Every stack in this environment inherits these variables. Reference one in a compose
        file as <code>${"{NAME}"}</code> under <code>environment:</code>. A secret is stored
        encrypted and never shown again, nor written to backups.
      </Typography>

      <SharedVariablesEditor entries={entries} onChange={setEntries} />

      <Box sx={{ display: "flex", justifyContent: "flex-end", mt: 4 }}>
        <Button
          variant="contained"
          startIcon={
            updateNetwork.isPending ? <CircularProgress size={16} color="inherit" /> : <SaveIcon />
          }
          disabled={updateNetwork.isPending}
          onClick={() =>
            updateNetwork.mutate({
              name: network.name!,
              environmentVariables: toNetworkEnvironmentVariables(entries),
            })
          }
        >
          Save
        </Button>
      </Box>

      <RedeployStacksDialog
        networkName={network.name!}
        stacks={outdated}
        open={outdated.length > 0}
        onClose={() => setOutdated([])}
      />
    </Box>
  );
}
