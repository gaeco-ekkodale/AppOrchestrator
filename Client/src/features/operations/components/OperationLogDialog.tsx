// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMutation, useQuery } from "@tanstack/react-query";
import {
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Typography,
} from "@mui/material";
import { OperationState, OperationsService } from "@/api/orchestrator";
import { useToast } from "@/features/shared/contexts/ToastContext";
import { getApiErrorMessage } from "@/utils/errorMessages";
import { isTerminal } from "../awaitOperation";
import { operationQueryOptions } from "../queries";
import { OperationLogPanel } from "./OperationLogPanel";

interface Props {
  operationId?: string | null;
  open: boolean;
  onClose: () => void;
}

/**
 * The output of one operation, on demand.
 *
 * A dialog rather than a panel on the page: the log matters while something is happening and
 * when it went wrong, and the rest of the time it is noise on a page that already has plenty.
 */
export function OperationLogDialog({ operationId, open, onClose }: Props) {
  const { showToast } = useToast();

  const { data: operation, isError } = useQuery({
    ...operationQueryOptions(operationId ?? ""),
    enabled: open && !!operationId,
  });

  const cancel = useMutation({
    mutationFn: () => OperationsService.cancelOperation(operationId!),
    onSuccess: () => showToast("Abbruch angefordert", "info"),
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Cancelling failed"), "error"),
  });

  const running = operation?.state !== undefined && !isTerminal(operation.state);

  return (
    <Dialog open={open} onClose={onClose} maxWidth="md" fullWidth>
      <DialogTitle>Verlauf</DialogTitle>

      <DialogContent dividers>
        {isError || (!operation && operationId) ? (
          <Typography variant="body2" sx={{
            color: "text.secondary"
          }}>
            No details about this action are available any more.
          </Typography>
        ) : (
          <OperationLogPanel operation={operation} />
        )}
      </DialogContent>

      <DialogActions>
        {running && (
          <Button
            color="warning"
            onClick={() => cancel.mutate()}
            disabled={cancel.isPending || operation?.state === OperationState.CANCELED}
          >
            Cancel
          </Button>
        )}
        <Button onClick={onClose}>Close</Button>
      </DialogActions>
    </Dialog>
  );
}
