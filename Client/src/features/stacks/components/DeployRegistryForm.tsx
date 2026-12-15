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
import { Link } from "react-router-dom";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Divider,
  MenuItem,
  TextField,
  Typography,
} from "@mui/material";
import CloudUploadIcon from "@mui/icons-material/CloudUpload";
import { EnvEditor } from "./EnvEditor";
import type { EnvEntry } from "./EnvEditor";
import { toEnvConfig } from "../envConfig";
import { createRoute } from "@/utils/routing";

interface DeployRegistryFormProps {
  networks: any[];
  registries: any[];
  noEnvironments: boolean;
  initialPackageId?: string;
  initialVersion?: string;
  isPending: boolean;
  isError: boolean;
  onSubmit: (data: {
    stackName: string;
    registryId: string;
    packageId: string;
    version: string;
    envConfig: Record<string, string> | undefined;
    networkName: string;
  }) => void;
}

export function DeployRegistryForm({
  networks,
  registries,
  noEnvironments,
  initialPackageId = "",
  initialVersion = "",
  isPending,
  isError,
  onSubmit,
}: DeployRegistryFormProps) {
  const [stackName, setStackName] = useState("");
  const [registryId, setRegistryId] = useState("");
  const [packageId, setPackageId] = useState(initialPackageId);
  const [version, setVersion] = useState(initialVersion);
  const [envEntries, setEnvEntries] = useState<EnvEntry[]>([]);
  const [networkName, setNetworkName] = useState("");

  const isRegistryValid =
    stackName.trim() && registryId && packageId.trim() && networkName;

  const handleSubmit = () => {
    onSubmit({
      stackName,
      registryId,
      packageId,
      version,
      envConfig: toEnvConfig(envEntries),
      networkName,
    });
  };

  return (
    <>
      <Typography variant="h6" gutterBottom sx={{
        fontWeight: "bold"
      }}>
        Stack-Konfiguration
      </Typography>
      <Divider sx={{ mb: 3 }} />

      {noEnvironments && (
        <Alert
          severity="warning"
          sx={{ mb: 3 }}
          action={
            <Button
              component={Link}
              to={createRoute("/environments")}
              size="small"
              color="inherit"
            >
              Create
            </Button>
          }
        >
          Create an environment first — a stack cannot be deployed without
          one.
        </Alert>
      )}

      <Box sx={{ display: "flex", flexDirection: "column", gap: 2.5 }}>
        <TextField
          label="Stack-Name"
          value={stackName}
          onChange={(e) => setStackName(e.target.value)}
          fullWidth
          required
          helperText="A name unique to this stack"
        />
        <TextField
          select
          label="Environment"
          value={networkName}
          onChange={(e) => setNetworkName(e.target.value)}
          fullWidth
          required
          disabled={noEnvironments}
          helperText="The network this stack joins"
        >
          {networks.map((n) => (
            <MenuItem key={n.name} value={n.name ?? ""}>
              {n.name}
            </MenuItem>
          ))}
        </TextField>
        <TextField
          select
          label="Registry"
          value={registryId}
          onChange={(e) => setRegistryId(e.target.value)}
          fullWidth
          required
          helperText="The registry the package is fetched from"
        >
          {registries.length === 0 && (
            <MenuItem disabled>No registries available</MenuItem>
          )}
          {registries.map((reg) => (
            <MenuItem key={reg.id} value={reg.id}>
              {reg.name} ({reg.baseUrl})
            </MenuItem>
          ))}
        </TextField>
        <TextField
          label="Package-ID"
          value={packageId}
          onChange={(e) => setPackageId(e.target.value)}
          fullWidth
          required
          helperText="ID of the package to deploy, as it is known in the registry"
        />
        <TextField
          label="Version"
          value={version}
          onChange={(e) => setVersion(e.target.value)}
          fullWidth
          helperText="Optional — leave empty for the latest version"
        />
      </Box>

      <Divider sx={{ my: 3 }} />
      <EnvEditor
        entries={envEntries}
        onChange={setEnvEntries}
        emptyLabel="Optional — use + to add variables."
      />

      {isError && (
        <Alert severity="error" sx={{ mt: 2 }}>
          The deployment failed. Check your input.
        </Alert>
      )}

      <Box
        sx={{
          mt: 3,
          display: "flex",
          justifyContent: "flex-end",
          gap: 2,
        }}
      >
        <Button component={Link} to={createRoute("/stacks")} variant="outlined">
          Cancel
        </Button>
        <Button
          variant="contained"
          startIcon={
            isPending ? (
              <CircularProgress size={16} color="inherit" />
            ) : (
              <CloudUploadIcon />
            )
          }
          onClick={handleSubmit}
          disabled={!isRegistryValid || isPending}
        >
          Deploy
        </Button>
      </Box>
    </>
  );
}
