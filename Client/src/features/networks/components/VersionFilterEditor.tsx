// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {useState} from "react";
import {Box, Button, Chip, InputAdornment, TextField, Typography} from "@mui/material";
import AddIcon from "@mui/icons-material/Add";

/**
 * Which versions an environment accepts, as three choices rather than a list of suffixes.
 *
 * Shared by the create dialog and the environment's own settings, which is why it lives here:
 * the two used to be the same code in two places, and only one of them ever got fixed.
 */
export type VersionMode = "all" | "stable" | "custom";

export function getVersionMode(suffixes: string[]): VersionMode {
  if (suffixes.length === 0) return "all";
  if (suffixes.length === 1 && suffixes[0] === "") return "stable";
  return "custom";
}

interface VersionFilterEditorProps {
  suffixes: string[];
  onChange: (suffixes: string[]) => void;
}

export function VersionFilterEditor({suffixes, onChange}: VersionFilterEditorProps) {
  const [customInput, setCustomInput] = useState("");
  const [mode, setModeState] = useState<VersionMode>(() => getVersionMode(suffixes));

  const setMode = (newMode: VersionMode) => {
    setModeState(newMode);
    if (newMode === "all") onChange([]);
    else if (newMode === "stable") onChange([""]);
    else onChange(suffixes.filter((s) => s !== ""));
  };

  const includesStable = suffixes.includes("");
  const toggleStable = () => {
    onChange(includesStable ? suffixes.filter((s) => s !== "") : [...suffixes, ""]);
  };

  const addCustom = () => {
    const trimmed = customInput.trim().toLowerCase();
    if (!trimmed || suffixes.includes(trimmed)) return;
    onChange([...suffixes, trimmed]);
    setCustomInput("");
  };
  const removeCustom = (s: string) => onChange(suffixes.filter((x) => x !== s));

  const modeDefs: {value: VersionMode; label: string; color: "primary" | "success" | "info"}[] = [
    {value: "all", label: "Anything goes", color: "primary"},
    {value: "stable", label: "Stable only", color: "success"},
    {value: "custom", label: "Custom", color: "info"},
  ];

  return (
    <Box>
      <Box sx={{display: "flex", gap: 1, mb: 2, flexWrap: "wrap"}}>
        {modeDefs.map(({value, label, color}) => (
          <Chip
            key={value}
            label={label}
            clickable
            color={mode === value ? color : "default"}
            variant={mode === value ? "filled" : "outlined"}
            onClick={() => setMode(value)}
          />
        ))}
      </Box>

      {mode === "all" && (
        <Typography variant="body2" sx={{
          color: "text.secondary"
        }}>
          Updates are offered for every version, finished or pre-release alike.
        </Typography>
      )}

      {mode === "stable" && (
        <Typography variant="body2" sx={{
          color: "text.secondary"
        }}>
          Only finished versions without a suffix are offered (e.&nbsp;g. <code>1.0.0</code>).
          Pre-releases such as <code>1.0.0-beta</code> are hidden.
        </Typography>
      )}

      {mode === "custom" && (
        <>
          <Typography
            variant="body2"
            sx={{
              color: "text.secondary",
              mb: 1.5
            }}>
            Pick which version suffixes are allowed. Stable versions can be included as well.
          </Typography>
          <Box sx={{display: "flex", flexWrap: "wrap", gap: 1, mb: 1.5, alignItems: "center"}}>
            <Chip
              label="Include stable"
              size="small"
              color={includesStable ? "success" : "default"}
              variant={includesStable ? "filled" : "outlined"}
              clickable
              onClick={toggleStable}
            />
            {suffixes
              .filter((s) => s !== "")
              .map((s) => (
                <Chip
                  key={s}
                  label={`-${s}`}
                  size="small"
                  color="info"
                  variant="outlined"
                  onDelete={() => removeCustom(s)}
                />
              ))}
            {suffixes.filter((s) => s !== "").length === 0 && !includesStable && (
              <Typography
                variant="body2"
                sx={{
                  color: "text.secondary",
                  fontStyle: "italic"
                }}>
                Nothing restricted yet …
              </Typography>
            )}
          </Box>
          <Box sx={{display: "flex", gap: 1}}>
            <TextField
              size="small"
              placeholder="Enter your own suffix, e.g. beta"
              value={customInput}
              onChange={(e) => setCustomInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter") {
                  e.preventDefault();
                  addCustom();
                }
              }}
              slotProps={{
                input: {
                  startAdornment: (
                    <InputAdornment position="start">
                      <Typography variant="body2" sx={{
                        color: "text.secondary"
                      }}>
                        -
                      </Typography>
                    </InputAdornment>
                  ),
                },
              }}
              sx={{flexGrow: 1, maxWidth: 300}}
            />
            <Button
              variant="outlined"
              size="small"
              startIcon={<AddIcon />}
              onClick={addCustom}
              disabled={!customInput.trim() || suffixes.includes(customInput.trim().toLowerCase())}
            >
              Add
            </Button>
          </Box>
        </>
      )}
    </Box>
  );
}
