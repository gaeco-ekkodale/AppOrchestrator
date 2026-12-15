// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { createContext, useCallback, useContext, useMemo, useState, ReactNode } from "react";
import {
  Alert,
  Box,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  IconButton,
  Snackbar,
  Tooltip,
} from "@mui/material";
import CloseIcon from "@mui/icons-material/Close";
import ContentCopyIcon from "@mui/icons-material/ContentCopy";
import CheckIcon from "@mui/icons-material/Check";

type Severity = "success" | "error" | "info" | "warning";

interface ToastContextType {
  showToast: (message: string, severity?: Severity) => void;
}

const ToastContext = createContext<ToastContextType | undefined>(undefined);

/** Longest single-line summary shown in the toast before it is truncated. */
const SUMMARY_MAX_LENGTH = 120;

const DIALOG_TITLES: Record<Severity, string> = {
  success: "Details",
  info: "Details",
  warning: "Warning",
  error: "Error details",
};

/**
 * Condenses a message to a single short line for the toast.
 *
 * Docker errors arrive as multi-line output, which a toast cannot show without
 * covering half the screen — the first line carries the gist, the rest goes in the dialog.
 */
function summarize(message: string): string {
  const firstLine = message
    .split("\n")
    .map((line) => line.trim())
    .find((line) => line.length > 0) ?? "";

  return firstLine.length > SUMMARY_MAX_LENGTH
    ? `${firstLine.slice(0, SUMMARY_MAX_LENGTH).trimEnd()}…`
    : firstLine;
}

export function ToastProvider({ children }: { children: ReactNode }) {
  const [open, setOpen] = useState(false);
  const [message, setMessage] = useState("");
  const [severity, setSeverity] = useState<Severity>("success");
  const [detailsOpen, setDetailsOpen] = useState(false);
  const [copied, setCopied] = useState(false);

  const showToast = useCallback((msg: string, sev: Severity = "success") => {
    setMessage(msg);
    setSeverity(sev);
    setOpen(true);
  }, []);

  const summary = summarize(message);

  // Anything the summary had to drop is worth offering in full.
  const hasDetails = summary !== message.trim();

  const handleClose = (_?: unknown, reason?: string) => {
    // A long error is easy to dismiss by accident while reaching for "More".
    if (reason === "clickaway") return;
    setOpen(false);
  };

  const openDetails = () => {
    setDetailsOpen(true);
    setOpen(false);
  };

  const closeDetails = () => {
    setDetailsOpen(false);
    setCopied(false);
  };

  const copyDetails = async () => {
    try {
      await navigator.clipboard.writeText(message);
      setCopied(true);
    } catch {
      // Clipboard access can be denied; the text stays selectable either way.
    }
  };

  const value = useMemo(() => ({ showToast }), [showToast]);

  return (
    <ToastContext.Provider value={value}>
      {children}

      <Snackbar
        open={open}
        // Errors stay until dismissed: four seconds is not enough to read a Docker failure.
        autoHideDuration={severity === "error" ? null : 4000}
        onClose={handleClose}
        anchorOrigin={{ vertical: "bottom", horizontal: "right" }}
        sx={{ maxWidth: { xs: "calc(100% - 32px)", sm: 460 } }}
      >
        <Alert
          severity={severity}
          variant="filled"
          sx={{
            width: "100%",
            alignItems: "center",
            // Lets the text column shrink so the ellipsis kicks in instead of the
            // message pushing the action buttons out of the toast.
            "& .MuiAlert-message": { minWidth: 0, flex: 1 },
          }}
          // MUI renders `action` INSTEAD of the built-in close button, so the close
          // control has to be part of it — otherwise a non-auto-hiding error toast
          // would have no way to be dismissed.
          action={
            <Box sx={{ display: "flex", alignItems: "center", gap: 0.5 }}>
              {hasDetails && (
                <Button
                  size="small"
                  color="inherit"
                  onClick={openDetails}
                  sx={{ whiteSpace: "nowrap", textDecoration: "underline" }}
                >
                  More
                </Button>
              )}
              <IconButton
                size="small"
                color="inherit"
                onClick={() => handleClose()}
                aria-label="Close"
              >
                <CloseIcon fontSize="small" />
              </IconButton>
            </Box>
          }
        >
          <Box
            sx={{
              // Keep the toast to one line; the full text lives in the dialog.
              overflow: "hidden",
              textOverflow: "ellipsis",
              whiteSpace: "nowrap",
            }}
            title={summary}
          >
            {summary}
          </Box>
        </Alert>
      </Snackbar>

      <Dialog open={detailsOpen} onClose={closeDetails} maxWidth="md" fullWidth>
        <DialogTitle>{DIALOG_TITLES[severity]}</DialogTitle>
        <DialogContent dividers>
          <Box
            component="pre"
            sx={{
              m: 0,
              fontFamily: "ui-monospace, SFMono-Regular, Menlo, Consolas, monospace",
              fontSize: 13,
              lineHeight: 1.6,
              // Docker output is pre-formatted but can carry very long image references.
              whiteSpace: "pre-wrap",
              wordBreak: "break-word",
              maxHeight: "60vh",
              overflow: "auto",
            }}
          >
            {message}
          </Box>
        </DialogContent>
        <DialogActions>
          <Tooltip title={copied ? "Copied" : "Copy to clipboard"}>
            <Button
              onClick={copyDetails}
              startIcon={copied ? <CheckIcon /> : <ContentCopyIcon />}
            >
              {copied ? "Copied" : "Copy"}
            </Button>
          </Tooltip>
          <Button onClick={closeDetails} variant="contained">
            Close
          </Button>
        </DialogActions>
      </Dialog>
    </ToastContext.Provider>
  );
}

export function useToast() {
  const context = useContext(ToastContext);
  if (!context) {
    throw new Error("useToast must be used within a ToastProvider");
  }
  return context;
}
