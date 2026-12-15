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
  Box,
  IconButton,
  InputAdornment,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import AddIcon from "@mui/icons-material/Add";
import LockIcon from "@mui/icons-material/Lock";
import LockOpenIcon from "@mui/icons-material/LockOpen";
import RemoveCircleOutlineIcon from "@mui/icons-material/RemoveCircleOutlined";
import VisibilityIcon from "@mui/icons-material/Visibility";
import VisibilityOffIcon from "@mui/icons-material/VisibilityOff";
import type { NetworkSharedVariable } from "../sharedVariables";

interface Props {
  entries: NetworkSharedVariable[];
  onChange: (entries: NetworkSharedVariable[]) => void;
}

/** Name/value rows of an environment's shared variables; each one can be a secret. */
export function SharedVariablesEditor({ entries, onChange }: Props) {
  // Which rows show their secret in plain text, by position.
  const [shown, setShown] = useState<Set<number>>(new Set());

  const update = (idx: number, change: Partial<NetworkSharedVariable>) =>
    onChange(entries.map((entry, i) => (i === idx ? { ...entry, ...change } : entry)));

  const remove = (idx: number) => {
    onChange(entries.filter((_, i) => i !== idx));
    setShown(new Set());
  };

  const toggleShown = (idx: number) =>
    setShown((prev) => {
      const next = new Set(prev);
      if (next.has(idx)) next.delete(idx);
      else next.add(idx);
      return next;
    });

  // Turning a stored secret into a plain variable drops its value: the client never had it.
  const toggleSecret = (idx: number, entry: NetworkSharedVariable) =>
    update(idx, entry.isSecret ? { isSecret: false, stored: false } : { isSecret: true });

  return (
    <>
      <Box sx={{ display: "flex", justifyContent: "space-between", alignItems: "center", mb: 1 }}>
        <Typography variant="subtitle2">Variables</Typography>
        <Tooltip title="Add variable">
          <IconButton
            size="small"
            color="primary"
            onClick={() => onChange([...entries, { key: "", value: "" }])}
          >
            <AddIcon fontSize="small" />
          </IconButton>
        </Tooltip>
      </Box>

      {entries.length === 0 && (
        <Typography variant="body2" sx={{ color: "text.secondary", mb: 2 }}>
          No shared variables yet. Use + to add one.
        </Typography>
      )}

      {entries.map((entry, idx) => {
        const masked = !!entry.isSecret && !shown.has(idx);
        const keepsStored = !!entry.stored && entry.value === "";
        return (
          <Box key={idx} sx={{ display: "flex", gap: 1, mb: 1, alignItems: "center" }}>
            <TextField
              label="Name"
              value={entry.key}
              onChange={(e) => update(idx, { key: e.target.value })}
              size="small"
              sx={{ flex: 1 }}
            />
            <TextField
              label="Value"
              type={masked ? "password" : "text"}
              value={entry.value}
              onChange={(e) => update(idx, { value: e.target.value })}
              placeholder={keepsStored ? "Stored; leave empty to keep it" : undefined}
              autoComplete={entry.isSecret ? "new-password" : undefined}
              size="small"
              sx={{ flex: 2 }}
              slotProps={{
                inputLabel: keepsStored ? { shrink: true } : undefined,
                input: entry.isSecret
                  ? {
                      endAdornment: (
                        <InputAdornment position="end">
                          <IconButton
                            size="small"
                            edge="end"
                            onClick={() => toggleShown(idx)}
                            aria-label={masked ? "Show value" : "Hide value"}
                          >
                            {masked ? (
                              <VisibilityIcon fontSize="small" />
                            ) : (
                              <VisibilityOffIcon fontSize="small" />
                            )}
                          </IconButton>
                        </InputAdornment>
                      ),
                    }
                  : undefined,
              }}
            />
            <Tooltip
              title={
                entry.isSecret
                  ? entry.stored
                    ? "Secret: stored encrypted. Click to make it a plain variable; the stored value is dropped."
                    : "Secret: stored encrypted and never shown again"
                  : "Plain variable. Click to make it a secret."
              }
            >
              <IconButton
                size="small"
                color={entry.isSecret ? "primary" : "default"}
                onClick={() => toggleSecret(idx, entry)}
                aria-pressed={!!entry.isSecret}
                aria-label="Secret"
              >
                {entry.isSecret ? <LockIcon fontSize="small" /> : <LockOpenIcon fontSize="small" />}
              </IconButton>
            </Tooltip>
            <Tooltip title="Remove">
              <IconButton size="small" color="error" onClick={() => remove(idx)}>
                <RemoveCircleOutlineIcon fontSize="small" />
              </IconButton>
            </Tooltip>
          </Box>
        );
      })}
    </>
  );
}
