// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useRef, useState } from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  Collapse,
  IconButton,
  Tooltip,
  Typography,
} from "@mui/material";
import ContentCopyIcon from "@mui/icons-material/ContentCopy";
import ExpandLessIcon from "@mui/icons-material/ExpandLess";
import ExpandMoreIcon from "@mui/icons-material/ExpandMore";
import { OperationDTO, OperationState } from "@/api/orchestrator";
import { isTerminal } from "../awaitOperation";
import { useOperationLog } from "../useOperationLog";

interface Props {
  /** The operation to show output for; nothing renders without one. */
  operation?: OperationDTO;
}

const STATE_COLOR: Record<OperationState, "info" | "success" | "error" | "warning"> = {
  [OperationState.QUEUED]: "info",
  [OperationState.RUNNING]: "info",
  [OperationState.SUCCEEDED]: "success",
  [OperationState.FAILED]: "error",
  [OperationState.CANCELED]: "warning",
  [OperationState.INTERRUPTED]: "warning",
};

/**
 * Shows what an operation is doing, and what it wrote.
 *
 * When it failed, the error is the answer and the transcript is not: the compose output ends
 * with the same message, preceded by a screen of pulls and container names nobody needs to
 * read. So the error stands alone and the output waits behind a toggle - still there for the
 * times the one-line message is not enough, but not in the way.
 *
 * While the operation is still running it is the other way round: the transcript is the only
 * thing there is to watch, so it is open.
 */
export function OperationLogPanel({ operation }: Props) {
  const { lines, loading, expired } = useOperationLog(operation?.id);
  const [copied, setCopied] = useState(false);
  const endRef = useRef<HTMLDivElement>(null);

  const state = operation?.state;
  const running = state !== undefined && !isTerminal(state);
  const errorSaysIt = !!operation?.error;

  // Derived rather than initialised, because an operation can fail while the dialog is
  // already open - and then the transcript has to step back on its own. A click pins it.
  const [pinned, setPinned] = useState<boolean | null>(null);
  const showOutput = pinned ?? !errorSaysIt;

  // Follow the output while it is still being written, but never yank the view away from
  // someone who scrolled back to read something.
  useEffect(() => {
    if (running && showOutput) endRef.current?.scrollIntoView({ block: "nearest" });
  }, [lines, running, showOutput]);

  if (!operation) return null;

  const copy = () => {
    // Built here rather than on every render: the panel re-renders once per streamed line,
    // and joining the whole transcript each time is quadratic work for a button nobody has
    // pressed yet.
    void navigator.clipboard.writeText(lines.map((line) => line.text ?? "").join("\n"));
    setCopied(true);
    setTimeout(() => setCopied(false), 1500);
  };

  return (
    <>
      <Box sx={{ display: "flex", alignItems: "center", gap: 1 }}>
        <Typography variant="h6" sx={{ flex: 1, minWidth: 0 }}>
          {operation.kind} log
        </Typography>

        {running && <CircularProgress size={16} />}

        <Chip
          size="small"
          label={operation.step ?? state}
          color={state ? STATE_COLOR[state] : "default"}
          variant={running ? "outlined" : "filled"}
        />

        {lines.length > 0 && showOutput && (
          <Tooltip title={copied ? "Kopiert" : "Ausgabe kopieren"}>
            <IconButton size="small" onClick={copy}>
              <ContentCopyIcon fontSize="small" />
            </IconButton>
          </Tooltip>
        )}
      </Box>

      {operation.error && (
        <Alert severity="error" sx={{ mt: 2, whiteSpace: "pre-wrap" }}>
          {operation.error}
        </Alert>
      )}

      {errorSaysIt && lines.length > 0 && (
        <Button
          size="small"
          sx={{ mt: 1 }}
          startIcon={showOutput ? <ExpandLessIcon /> : <ExpandMoreIcon />}
          onClick={() => setPinned(!showOutput)}
        >
          {showOutput ? "Hide output" : `Full output (${lines.length} lines)`}
        </Button>
      )}

      <Collapse in={showOutput} unmountOnExit>
        <Box
          sx={{
            mt: 2,
            p: 1.5,
            maxHeight: 360,
            overflow: "auto",
            borderRadius: 1,
            bgcolor: "action.hover",
            fontFamily: "monospace",
            fontSize: "0.8rem",
          }}
        >
          {expired && (
            <Typography variant="body2" sx={{
              color: "text.secondary"
            }}>
              The output of this operation is no longer available.
            </Typography>
          )}

          {!expired && lines.length === 0 && (
            <Typography variant="body2" sx={{
              color: "text.secondary"
            }}>
              {loading
                ? "Loading output …"
                : state === OperationState.SUCCEEDED
                  ? "Finished successfully. Output is only kept when something fails."
                  : "No output yet."}
            </Typography>
          )}

          {lines.map((line) => (
            <Box
              key={line.index}
              component="div"
              sx={{
                whiteSpace: "pre-wrap",
                wordBreak: "break-word",
                // stderr is where Docker writes progress as well as errors, so it is a hint,
                // not a severity - hence a muted colour rather than a red one.
                color: line.stream === "stderr" ? "warning.main" : "text.primary",
              }}
            >
              {line.text}
            </Box>
          ))}

          <div ref={endRef} />
        </Box>
      </Collapse>
    </>
  );
}
