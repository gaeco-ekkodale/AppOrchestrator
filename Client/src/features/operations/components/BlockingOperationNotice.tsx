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
import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  Alert,
  AlertTitle,
  Box,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
} from "@mui/material";
import { type OperationDTO, OperationState, OperationsService } from "@/api/orchestrator";
import { useToast } from "@/features/shared/contexts/ToastContext";
import { getApiErrorMessage } from "@/utils/errorMessages";
import { OperationLogDialog } from "./OperationLogDialog";
import { canRetryAfterInterruption, operationKindLabel } from "../operationLabels";

interface Props {
  operation: OperationDTO;
  /** Name of the stack the notice sits on; the operation may belong to another one (an environment backup). */
  projectName?: string;
}

type Confirm = "force" | "release" | null;

/**
 * Says which operation holds a stack and offers the way out: cancel a running one (and force
 * it when it does not react), release or retry one a restart interrupted.
 */
export function BlockingOperationNotice({ operation, projectName }: Props) {
  const { showToast } = useToast();
  const queryClient = useQueryClient();
  const [logOpen, setLogOpen] = useState(false);
  const [confirm, setConfirm] = useState<Confirm>(null);

  const id = operation.id!;
  const kind = operationKindLabel(operation.kind);
  const interrupted = operation.state === OperationState.INTERRUPTED;
  const cancelRequested = !!operation.cancelRequestedAt;
  const foreign = projectName && operation.projectName && operation.projectName !== projectName;

  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ["stacks"] });
    void queryClient.invalidateQueries({ queryKey: ["operations", id] });
  };

  const onError = (fallback: string) => (err: unknown) =>
    showToast(getApiErrorMessage(err, fallback), "error");

  const cancel = useMutation({
    mutationFn: (force: boolean) => OperationsService.cancelOperation(id, force),
    onSuccess: (_, force) => {
      showToast(force ? "Operation beendet, Stack freigegeben" : "Abbruch angefordert", "info");
      refresh();
    },
    onError: onError("Abbrechen fehlgeschlagen"),
  });

  const release = useMutation({
    mutationFn: () => OperationsService.releaseOperation(id),
    onSuccess: () => {
      showToast("Stack freigegeben", "success");
      refresh();
    },
    onError: onError("Freigeben fehlgeschlagen"),
  });

  const retry = useMutation({
    mutationFn: () => OperationsService.retryOperation(id),
    onSuccess: () => {
      showToast("Bereitstellung wird wiederholt", "info");
      refresh();
    },
    onError: onError("Wiederholen fehlgeschlagen"),
  });

  const busy = cancel.isPending || release.isPending || retry.isPending;
  const where = foreign ? ` (Stack ${operation.stackName ?? operation.projectName})` : "";

  return (
    <>
      {interrupted ? (
        <Alert severity="warning" sx={{ mb: 2 }}>
          <AlertTitle>Gesperrt: {kind}{where} wurde unterbrochen</AlertTitle>
          Der Orchestrator wurde neu gestartet, bevor diese Aktion fertig war. Bis sie freigegeben
          ist, nimmt der Stack keine weitere Aktion an. Prüfe vorher im Verlauf, wie weit sie kam,
          und an den Containern, welche Version läuft.
          <Box sx={{ display: "flex", gap: 1, mt: 1.5, flexWrap: "wrap" }}>
            <Button size="small" onClick={() => setLogOpen(true)}>
              Verlauf
            </Button>
            {canRetryAfterInterruption(operation.kind) && (
              <Button size="small" variant="outlined" disabled={busy} onClick={() => retry.mutate()}>
                Wiederholen
              </Button>
            )}
            <Button
              size="small"
              variant="contained"
              color="warning"
              disabled={busy}
              onClick={() => setConfirm("release")}
            >
              Freigeben
            </Button>
          </Box>
        </Alert>
      ) : (
        <Alert severity="info" sx={{ mb: 2 }}>
          <AlertTitle>
            {kind}{where} {operation.state === OperationState.QUEUED ? "wartet" : "läuft"}
            {operation.step ? `: ${operation.step}` : ""}
          </AlertTitle>
          {cancelRequested
            ? "Abbruch angefordert. Reagiert die Aktion nicht, kannst du sie beenden; der Stack wird dann sofort freigegeben."
            : "Solange sie läuft, nimmt der Stack keine weitere Aktion an."}
          <Box sx={{ display: "flex", gap: 1, mt: 1.5, flexWrap: "wrap" }}>
            <Button size="small" onClick={() => setLogOpen(true)}>
              Verlauf
            </Button>
            {cancelRequested ? (
              <Button
                size="small"
                variant="contained"
                color="warning"
                disabled={busy}
                onClick={() => setConfirm("force")}
              >
                Abbruch erzwingen
              </Button>
            ) : (
              <Button
                size="small"
                variant="outlined"
                color="warning"
                disabled={busy}
                onClick={() => cancel.mutate(false)}
              >
                Abbrechen
              </Button>
            )}
          </Box>
        </Alert>
      )}

      <OperationLogDialog operationId={id} open={logOpen} onClose={() => setLogOpen(false)} />

      <Dialog open={confirm !== null} onClose={() => setConfirm(null)} maxWidth="sm">
        <DialogTitle>
          {confirm === "force" ? "Abbruch erzwingen?" : "Stack freigeben?"}
        </DialogTitle>
        <DialogContent>
          <DialogContentText component="div">
            {confirm === "force" ? (
              <>
                Die Aktion wird als abgebrochen beendet, ohne auf sie zu warten, und der Stack wird
                freigegeben. Was Docker schon getan hat, bleibt. Vorbereitete Registrierungen werden
                zurückgenommen.
              </>
            ) : (
              <>
                Vor dem Freigeben prüfen:
                <ul>
                  <li>Laufen die Container, und in welcher Version?</li>
                  <li>Wie weit kam die Aktion laut Verlauf?</li>
                </ul>
                Freigeben setzt nichts zurück und wiederholt nichts. Was die Aktion bei der
                Plattform angemeldet hatte, wird zurückgenommen. Danach den Stack bei Bedarf neu
                deployen.
              </>
            )}
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setConfirm(null)}>Abbrechen</Button>
          <Button
            color="warning"
            variant="contained"
            onClick={() => {
              if (confirm === "force") cancel.mutate(true);
              else release.mutate();
              setConfirm(null);
            }}
          >
            {confirm === "force" ? "Beenden" : "Freigeben"}
          </Button>
        </DialogActions>
      </Dialog>
    </>
  );
}
