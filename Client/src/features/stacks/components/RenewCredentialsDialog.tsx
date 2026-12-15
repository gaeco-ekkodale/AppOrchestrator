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

export function RenewCredentialsDialog({ open, stackName, onConfirm, onClose }: Props) {
  return (
    <Dialog open={open} onClose={onClose} maxWidth="xs" fullWidth>
      <DialogTitle>Secret erneuern</DialogTitle>
      <DialogContent>
        <DialogContentText>
          Der Plattform-Host erzeugt ein neues Secret für <strong>{stackName}</strong>; das alte
          bleibt eine Übergangszeit gültig. Danach werden die Container des Stacks mit dem neuen
          Secret neu erstellt.
        </DialogContentText>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Abbrechen</Button>
        <Button onClick={onConfirm} variant="contained">
          Secret erneuern
        </Button>
      </DialogActions>
    </Dialog>
  );
}
