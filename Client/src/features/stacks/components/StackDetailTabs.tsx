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
import { Box, Paper, Tab, Tabs } from "@mui/material";
import TuneIcon from "@mui/icons-material/Tune";
import { StackDetailsDTO } from "@/api/orchestrator";
import { StackConfigurationSection } from "./StackConfigurationSection";

export type StackDetailTab = "configuration";

interface TabDef {
  value: StackDetailTab;
  label: string;
  icon: ReactElement;
  render: (stack: StackDetailsDTO) => ReactElement;
}

const TABS: TabDef[] = [
  {
    value: "configuration",
    label: "Configuration",
    icon: <TuneIcon />,
    render: (stack) => <StackConfigurationSection stack={stack} />,
  },
];

interface Props {
  stack: StackDetailsDTO;
}

/**
 * The per-stack panels, one tab each.
 *
 * Configuration so far; further panels join it as tabs. The configuration is
 * no longer behind an expander — editing a stack is the main reason to open its page.
 */
export function StackDetailTabs({ stack }: Props) {
  const [tab, setTab] = useState<StackDetailTab>("configuration");
  const active = TABS.find((t) => t.value === tab) ?? TABS[0];

  return (
    <Paper sx={{ borderRadius: 2, mb: 2 }}>
      <Tabs
        value={active.value}
        onChange={(_, next: StackDetailTab) => setTab(next)}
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

      <Box sx={{ p: 3 }}>{active.render(stack)}</Box>
    </Paper>
  );
}
