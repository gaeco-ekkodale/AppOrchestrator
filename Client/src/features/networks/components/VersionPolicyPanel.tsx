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
  Button,
  CircularProgress,
  Divider,
  FormControlLabel,
  FormGroup,
  FormHelperText,
  Switch,
  Typography,
} from "@mui/material";
import SaveIcon from "@mui/icons-material/Save";
import type { NetworkDTO } from "@/api/orchestrator";
import { useUpdateNetworkMutation } from "../hooks/useNetworkMutations";
import { VersionFilterEditor } from "./VersionFilterEditor";

interface Props {
  network: NetworkDTO;
}

/**
 * Which package versions this environment accepts.
 *
 * Saves only the version policy, for the same reason the shared variables save only
 * themselves: omitted fields are left untouched by the update endpoint.
 */
export function VersionPolicyPanel({ network }: Props) {
  const [suffixes, setSuffixes] = useState<string[]>(() => network.allowedVersionSuffixes ?? []);
  const [rules, setRules] = useState(() => ({
    allowPreReleases: network.allowPreReleases ?? true,
    requireFixedImageTags: network.requireFixedImageTags ?? false,
    allowDowngrade: network.allowDowngrade ?? true,
  }));

  const ruleSwitch = (key: keyof typeof rules, label: string, help: string) => (
    <Box>
      <FormControlLabel
        label={label}
        control={
          <Switch
            checked={rules[key]}
            onChange={(e) => setRules((r) => ({ ...r, [key]: e.target.checked }))}
          />
        }
      />
      <FormHelperText sx={{ mt: 0, mb: 1 }}>{help}</FormHelperText>
    </Box>
  );

  const updateNetwork = useUpdateNetworkMutation(undefined, "Version policy saved");

  return (
    <Box>
      <Typography
        variant="body2"
        sx={{
          color: "text.secondary",
          mb: 2
        }}>
        Decides which updates are offered for stacks in this environment, and which versions may
        be deployed into it.
      </Typography>

      <VersionFilterEditor suffixes={suffixes} onChange={setSuffixes} />

      <Divider sx={{ my: 3 }} />

      <FormGroup>
        {ruleSwitch(
          "allowPreReleases",
          "Allow pre-releases",
          "Versions the registry marks as pre-release may be deployed.",
        )}
        {ruleSwitch(
          "requireFixedImageTags",
          "Require fixed image tags",
          "Refuse packages whose images have no tag, a latest tag or a tag from a variable.",
        )}
        {ruleSwitch(
          "allowDowngrade",
          "Allow downgrades",
          "A stack may be updated to an older version.",
        )}
      </FormGroup>

      <Box sx={{ display: "flex", justifyContent: "flex-end", mt: 4 }}>
        <Button
          variant="contained"
          startIcon={
            updateNetwork.isPending ? <CircularProgress size={16} color="inherit" /> : <SaveIcon />
          }
          disabled={updateNetwork.isPending}
          onClick={() =>
            updateNetwork.mutate({
              name: network.name!,
              allowedVersionSuffixes: suffixes,
              ...rules,
            })
          }
        >
          Save
        </Button>
      </Box>
    </Box>
  );
}
