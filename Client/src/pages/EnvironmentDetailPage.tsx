// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState, type ReactElement } from "react";
import { Link, useParams } from "react-router-dom";
import {
  Alert,
  Box,
  Button,
  Chip,
  Container,
  Paper,
  Tab,
  Tabs,
  Typography,
} from "@mui/material";
import ArrowBackIcon from "@mui/icons-material/ArrowBack";
import PublicIcon from "@mui/icons-material/Public";
import FilterAltIcon from "@mui/icons-material/FilterAlt";
import TuneIcon from "@mui/icons-material/Tune";
import type { NetworkDTO } from "@/api/orchestrator";
import { SharedVariablesPanel } from "@/features/networks/components/SharedVariablesPanel";
import { VersionPolicyPanel } from "@/features/networks/components/VersionPolicyPanel";
import { useNetworks } from "@/features/networks/hooks/useNetworks";
import { EnvironmentNotices } from "@/features/networks/components/EnvironmentNotices";
import { LoadingSpinner } from "@/features/shared/components";
import { createRoute } from "@/utils/routing";

type EnvironmentTab = "variables" | "versions";

interface TabDef {
  value: EnvironmentTab;
  label: string;
  icon: ReactElement;
  render: (network: NetworkDTO) => ReactElement;
}

const TABS: TabDef[] = [
  {
    value: "variables",
    label: "Shared Variables",
    icon: <TuneIcon />,
    // Keyed on the environment so switching to another one starts from its values rather
    // than keeping the form state of the one before.
    render: (network) => <SharedVariablesPanel key={network.name} network={network} />,
  },
  {
    value: "versions",
    label: "Versions",
    icon: <FilterAltIcon />,
    render: (network) => <VersionPolicyPanel key={network.name} network={network} />,
  },
];

/**
 * One environment, with the settings that have outgrown a row in a table.
 *
 * A page rather than a modal: shared variables reach every stack in the environment, which is
 * not something to decide in a box that vanishes when you click beside it, and a page can be
 * linked to.
 *
 * One tab per decision, each saving only its own field. That relies on the update endpoint
 * leaving omitted fields alone.
 */
function EnvironmentDetailPage() {
  const { name = "" } = useParams();
  const { networks, isLoading } = useNetworks();
  const [tab, setTab] = useState<EnvironmentTab>("variables");

  const network = networks.find((n) => n.name === name);
  const active = TABS.find((t) => t.value === tab) ?? TABS[0];

  if (isLoading) return <LoadingSpinner />;

  if (!network) {
    return (
      <Container maxWidth="lg" sx={{ py: 4 }}>
        <Alert severity="error">This environment does not exist.</Alert>
      </Container>
    );
  }

  return (
    <Container maxWidth="lg" sx={{ py: 4 }}>
      <Button
        component={Link}
        to={createRoute("/environments")}
        startIcon={<ArrowBackIcon />}
        sx={{ mb: 2 }}
      >
        Back to the overview
      </Button>

      <Paper sx={{ px: 3, py: 2, mb: 2, borderRadius: 2 }}>
        <Box sx={{ display: "flex", alignItems: "center", gap: 1.5, flexWrap: "wrap" }}>
          <PublicIcon color="primary" />
          <Typography
            variant="h5"
            sx={{
              fontWeight: "bold",
              flex: 1,
              minWidth: 0
            }}>
            {network.name}
          </Typography>
          <Chip
            size="small"
            label={`${network.stacks?.length ?? 0} Stacks`}
            variant="outlined"
          />
        </Box>
      </Paper>

      <EnvironmentNotices notices={network.notices} />

      <Paper sx={{ borderRadius: 2 }}>
        <Tabs
          value={active.value}
          onChange={(_, next: EnvironmentTab) => setTab(next)}
          sx={{ borderBottom: 1, borderColor: "divider", px: 2 }}
        >
          {TABS.map((t) => (
            <Tab
              key={t.value}
              value={t.value}
              label={t.label}
              icon={t.icon}
              iconPosition="start"
              sx={{ minHeight: 48 }}
            />
          ))}
        </Tabs>

        <Box sx={{ p: 3 }}>{active.render(network)}</Box>
      </Paper>
    </Container>
  );
}

export default EnvironmentDetailPage;
