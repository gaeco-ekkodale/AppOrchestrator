// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
} from "@mui/material";

interface Props {
  open: boolean;
  stackName?: string;
  onConfirm: () => void;
  onClose: () => void;
}

/**
 * Confirmation for deleting a stack. There is no pending state: deletion is queued on the
 * server, so the dialog closes on confirm and the stack disappears from the overview while
 * the containers are still coming down.
 */
export function DeleteStackDialog({open, stackName, onConfirm, onClose}: Props) {
  return (
    <Dialog open={open} onClose={onClose} maxWidth="xs" fullWidth>
      <DialogTitle>Delete stack</DialogTitle>
      <DialogContent>
        <DialogContentText>
          Really delete the stack <strong>{stackName}</strong>? This stops every
          container and removes all its data for good.
        </DialogContentText>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button onClick={onConfirm} color="error" variant="contained">
          Delete
        </Button>
      </DialogActions>
    </Dialog>
  );
}
