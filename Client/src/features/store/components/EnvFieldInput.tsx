// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState, type ReactNode } from "react";
import {
  Box,
  FormControl,
  FormControlLabel,
  FormHelperText,
  IconButton,
  InputAdornment,
  MenuItem,
  Switch,
  TextField,
} from "@mui/material";
import VisibilityIcon from "@mui/icons-material/Visibility";
import VisibilityOffIcon from "@mui/icons-material/VisibilityOff";
import type { EnvSchemaField } from "@/features/registryClient/envSchema";

export interface EnvFieldInputProps {
  field: EnvSchemaField;
  value: string;
  onChange: (value: string) => void;
  label: string;
  /** Shown instead of the helper text and marks the field red. */
  error?: string;
  helperText?: ReactNode;
  required?: boolean;
  placeholder?: string;
  size?: "small" | "medium";
  /** Rendered at the end of the field, e.g. a share button. */
  adornment?: ReactNode;
}

/** The input control for a schema field's type; the value is always the string the container gets. */
export function EnvFieldInput({
  field,
  value,
  onChange,
  label,
  error,
  helperText,
  required,
  placeholder,
  size,
  adornment,
}: EnvFieldInputProps) {
  const [show, setShow] = useState(false);
  const helper = error ?? helperText;

  if (field.type === "boolean") {
    return (
      <Box sx={{ display: "flex", alignItems: "flex-start", gap: 1 }}>
        <FormControl error={!!error} required={required} sx={{ flex: 1 }}>
          <FormControlLabel
            label={label}
            control={
              <Switch
                checked={value === "true"}
                onChange={(e) => onChange(e.target.checked ? "true" : "false")}
                size={size}
              />
            }
          />
          {helper && <FormHelperText sx={{ mt: 0 }}>{helper}</FormHelperText>}
        </FormControl>
        {adornment}
      </Box>
    );
  }

  if (field.type === "select") {
    const unknown = value !== "" && !field.options.some((o) => o.value === value);
    return (
      <Box sx={{ display: "flex", alignItems: "flex-start", gap: 1 }}>
        <TextField
          select
          label={label}
          value={value}
          onChange={(e) => onChange(e.target.value)}
          required={required}
          error={!!error}
          helperText={helper}
          size={size}
          fullWidth
        >
          {!required && (
            <MenuItem value="">
              <em>None</em>
            </MenuItem>
          )}
          {unknown && (
            <MenuItem value={value} disabled>
              {value}
            </MenuItem>
          )}
          {field.options.map((o) => (
            <MenuItem key={o.value} value={o.value}>
              {o.label}
            </MenuItem>
          ))}
        </TextField>
        {adornment && <Box sx={{ pt: 1 }}>{adornment}</Box>}
      </Box>
    );
  }

  const masked = field.secret && !show;
  const endAdornment =
    field.secret || adornment ? (
      <InputAdornment position="end">
        {field.secret && (
          <IconButton
            size="small"
            onClick={() => setShow((s) => !s)}
            edge="end"
            aria-label={show ? "Hide value" : "Show value"}
          >
            {show ? <VisibilityOffIcon fontSize="small" /> : <VisibilityIcon fontSize="small" />}
          </IconButton>
        )}
        {adornment}
      </InputAdornment>
    ) : undefined;

  const inputType = masked ? "password" : field.type === "number" ? "number" : "text";
  const htmlInput =
    field.type === "number"
      ? { min: field.min, max: field.max, step: "any" }
      : field.type === "url"
        ? { inputMode: "url" as const }
        : undefined;

  return (
    <TextField
      label={label}
      type={inputType}
      value={value}
      onChange={(e) => onChange(e.target.value)}
      required={required}
      error={!!error}
      helperText={helper}
      placeholder={placeholder}
      size={size}
      fullWidth
      autoComplete={field.secret ? "new-password" : undefined}
      slotProps={{
        input: endAdornment ? { endAdornment } : undefined,
        htmlInput,
      }}
    />
  );
}
