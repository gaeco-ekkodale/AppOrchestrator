// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMemo } from "react";
import {
  Box,
  Typography,
  Alert,
  CircularProgress,
  Tooltip,
} from "@mui/material";
import InfoOutlinedIcon from "@mui/icons-material/InfoOutlined";
import { EnvFieldInput } from "@/features/store/components/EnvFieldInput";
import { aggregateEnvSchemas, aggregatedFieldError } from "../utils/envAggregation";
import { useMergedEnvSchemas, type AppWithSchema } from "../hooks/useMergedEnvSchemas";

export interface ProjectSecretsFormProps {
  apps: AppWithSchema[];
  values: Record<string, string>;
  onChange: (values: Record<string, string>) => void;
  sharedVarKeys: Set<string>;
}

export function ProjectSecretsForm({
  apps,
  values,
  onChange,
  sharedVarKeys,
}: ProjectSecretsFormProps) {
  const { schemas, isLoading, error } = useMergedEnvSchemas(apps);
  const aggregatedFields = useMemo(
    () => aggregateEnvSchemas(schemas, sharedVarKeys),
    [schemas, sharedVarKeys],
  );

  const handleFieldChange = (fieldName: string, value: string) => {
    onChange({ ...values, [fieldName]: value });
  };

  if (isLoading) {
    return (
      <Box sx={{ display: "flex", justifyContent: "center", py: 4 }}>
        <CircularProgress size={28} />
      </Box>
    );
  }

  if (error) {
    return (
      <Alert severity="warning">
        The env schemas could not be loaded: {error}
      </Alert>
    );
  }

  if (aggregatedFields.length === 0) {
    return (
      <Alert severity="info">
        Every env variable either has a default or comes from the environment. Nothing else
        needs configuring.
      </Alert>
    );
  }

  return (
    <Box>
      <Box sx={{ display: "flex", alignItems: "center", gap: 1, mb: 2 }}>
        <Typography variant="h6" sx={{
          fontWeight: "bold"
        }}>
          Erforderliche Einstellungen
        </Typography>
        <Tooltip title="Only fields without a default that the environment does not provide">
          <InfoOutlinedIcon fontSize="small" sx={{ color: "text.secondary" }} />
        </Tooltip>
      </Box>

      <Box sx={{ display: "flex", flexDirection: "column", gap: 2 }}>
        {aggregatedFields.map((aggregated) => (
          <Box key={aggregated.field.name}>
            <EnvFieldInput
              field={aggregated.field}
              label={aggregated.field.label}
              value={values[aggregated.field.name] ?? ""}
              onChange={(v) => handleFieldChange(aggregated.field.name, v)}
              error={aggregatedFieldError(aggregated, values[aggregated.field.name])}
              helperText={aggregated.field.description}
              required
              size="small"
            />

            {aggregated.appliesTo.length > 1 && (
              <Typography
                variant="caption"
                sx={{
                  color: "text.secondary",
                  mt: 0.5,
                  display: "block"
                }}>
                Applies to: {aggregated.appliesTo.join(", ")}
              </Typography>
            )}
          </Box>
        ))}
      </Box>
    </Box>
  );
}
