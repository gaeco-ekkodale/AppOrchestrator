// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Alert, AlertTitle, Box } from "@mui/material";
import type { EnvironmentNoticeDTO } from "@/api/orchestrator";

/** German titles for the sources the orchestrator knows; others show their source name. */
const TITLES: Record<string, string> = {
  "mfe-sync": "Abgleich mit dem Plattform-Host ausstehend",
  "platform-key": "Anmeldung beim Plattform-Host fehlgeschlagen",
};

const HINTS: Record<string, string> = {
  "mfe-sync":
    "Die Stacks laufen, aber der Plattform-Host kennt ihren Stand noch nicht. Der Abgleich wird regelmäßig wiederholt.",
  "platform-key":
    "Der Plattform-Host dieser Umgebung trägt keinen Schlüssel im Label orchestrator.platform.key oder lehnt ihn ab. Installiere den Plattform-Host neu.",
};

interface Props {
  notices?: EnvironmentNoticeDTO[];
}

/** Problems of an environment that are not tied to one operation. */
export function EnvironmentNotices({ notices }: Props) {
  if (!notices?.length) return null;

  return (
    <Box sx={{ display: "flex", flexDirection: "column", gap: 1, mb: 2 }}>
      {notices.map((notice) => {
        const source = notice.source ?? "";
        return (
          <Alert key={source} severity="warning">
            <AlertTitle>{TITLES[source] ?? source}</AlertTitle>
            {HINTS[source] && <Box sx={{ mb: 0.5 }}>{HINTS[source]}</Box>}
            <Box component="code" sx={{ fontSize: "0.8rem", wordBreak: "break-word" }}>
              {notice.message}
            </Box>
            {notice.since && (
              <Box sx={{ fontSize: "0.75rem", color: "text.secondary", mt: 0.5 }}>
                Seit {new Date(notice.since).toLocaleString("de-DE")}
              </Box>
            )}
          </Alert>
        );
      })}
    </Box>
  );
}
