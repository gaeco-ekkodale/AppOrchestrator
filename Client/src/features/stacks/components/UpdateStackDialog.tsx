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
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
} from "@mui/material";
import {preReleaseOf} from "@/utils/versions";

interface Props {
  open: boolean;
  currentVersion?: string | null;
  targetVersion: string;
  onConfirm: () => void;
  onClose: () => void;
}

/**
 * Confirmation for a version update. Like the delete dialog it has no pending state: the
 * update is queued on the server, so the dialog closes on confirm and the stack reports its
 * own progress from there.
 */
export function UpdateStackDialog({
  open,
  currentVersion,
  targetVersion,
  onConfirm,
  onClose,
}: Props) {
  const isPreRelease = preReleaseOf(targetVersion) !== null;

  return (
    <Dialog open={open} onClose={onClose} maxWidth="xs" fullWidth>
      <DialogTitle>Confirm update</DialogTitle>
      <DialogContent>
        <DialogContentText component="div">
          {isPreRelease && (
            <Chip
              label="Versioned channel"
              color="info"
              size="small"
              sx={{ mb: 1.5, display: "flex", width: "fit-content" }}
            />
          )}
          The stack goes from <strong>{currentVersion ?? "-"}</strong> to{" "}
          <strong>{targetVersion}</strong>.
        </DialogContentText>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button onClick={onConfirm} color="primary" variant="contained">
          Update now
        </Button>
      </DialogActions>
    </Dialog>
  );
}
