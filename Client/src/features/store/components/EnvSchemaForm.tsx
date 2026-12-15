// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Fragment, useEffect, useMemo, useState } from "react";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  IconButton,
  InputAdornment,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import InfoOutlinedIcon from "@mui/icons-material/InfoOutlined";
import LinkIcon from "@mui/icons-material/Link";
import AddLinkIcon from "@mui/icons-material/AddLink";
import DataObjectIcon from "@mui/icons-material/DataObject";
import { useEnvSchema } from "@/features/registryClient/hooks/useEnvSchema";
import {
  envFieldError,
  groupEnvFields,
  isAdvancedField,
  isEnvFieldMissing,
  type EnvSchemaField,
  type EnvValueSources,
} from "@/features/registryClient/envSchema";
import { useAddSharedVariable } from "@/features/networks/hooks/useAddSharedVariable";
import {
  providedSharedNames,
  type NetworkSharedVariable,
} from "@/features/networks/sharedVariables";
import { EnvFieldInput } from "./EnvFieldInput";

/** Help text below a field: its description, then where a value comes from when it stays empty. */
function envFieldHelp(field: EnvSchemaField, value: string, secretStored: boolean): string | undefined {
  const hint = secretStored
    ? "Ein Wert ist gespeichert; leer lassen, um ihn zu behalten."
    : value
      ? undefined
      : field.generate
        ? "Wird beim ersten Deployment erzeugt, wenn leer."
        : field.default
          ? `Leer lassen für den Standardwert ${field.default}.`
          : undefined;
  return [field.description, hint].filter(Boolean).join(" ") || undefined;
}

/** Help text of a field the environment provides, and what happens to the stack's own value. */
function sharedFieldHelp(
  field: EnvSchemaField,
  networkName: string | undefined,
  ownValue: string | undefined,
  ownSecret: boolean,
): string {
  const from = networkName
    ? `Kommt aus der geteilten Variable der Umgebung „${networkName}“.`
    : "Kommt aus den geteilten Variablen der Umgebung.";
  const overridden = ownSecret
    ? " Das gespeicherte Secret des Stacks wird überschrieben."
    : ownValue
      ? ` Der eigene Wert des Stacks (${ownValue}) wird überschrieben.`
      : "";
  return [field.description, from + overridden].filter(Boolean).join(" ");
}

// ─── Single schema field ──────────────────────────────────────────────────────
function SchemaField({
  field,
  value,
  onChange,
  sharedValue,
  showVarNames,
  sources,
  networkName,
  onShare,
  shareHint,
}: {
  field: EnvSchemaField;
  value: string;
  onChange: (v: string) => void;
  sharedValue?: string;
  showVarNames: boolean;
  sources: EnvValueSources;
  networkName?: string;
  /** Set in the expert view: promotes this field to a shared variable of the environment. */
  onShare?: () => void;
  /** Tooltip for the share button; when set without onShare the button is disabled. */
  shareHint?: string;
}) {
  const label = showVarNames ? field.name : field.label || field.name;

  if (sharedValue !== undefined)
    return (
      <TextField
        label={label}
        value={sharedValue}
        helperText={sharedFieldHelp(
          field,
          networkName,
          sources.stored?.[field.name],
          !!sources.storedSecrets?.has(field.name),
        )}
        fullWidth
        disabled
        slotProps={{
          input: {
            endAdornment: (
              <InputAdornment position="end">
                <Tooltip title="Geteilte Variable der Umgebung">
                  <LinkIcon fontSize="small" color="primary" />
                </Tooltip>
              </InputAdornment>
            ),
          },
        }}
      />
    );

  const shareButton = shareHint ? (
    <Tooltip title={shareHint}>
      <span>
        <IconButton
          size="small"
          edge="end"
          color="primary"
          onClick={onShare}
          disabled={!onShare}
          aria-label="Add to the shared variables"
        >
          <AddLinkIcon fontSize="small" />
        </IconButton>
      </span>
    </Tooltip>
  ) : undefined;

  const secretStored = field.secret && !value && !!sources.storedSecrets?.has(field.name);

  return (
    <EnvFieldInput
      field={field}
      value={value}
      onChange={onChange}
      label={label}
      error={envFieldError(field, value, sources)}
      helperText={envFieldHelp(field, value, secretStored)}
      required={isRequiredMarker(field, sources)}
      placeholder={secretStored ? "••••••••" : undefined}
      adornment={shareButton}
    />
  );
}

/**
 * The asterisk: a value has to be entered, because nothing else provides one - no default, no
 * generated value, no stored secret, no shared variable of the environment.
 */
function isRequiredMarker(field: EnvSchemaField, sources: EnvValueSources): boolean {
  return isEnvFieldMissing(field, "", sources);
}

// ─── Public component ─────────────────────────────────────────────────────────
export interface EnvSchemaFormProps {
  registryId: string;
  packageId: string;
  version: string;
  values: Record<string, string>;
  onChange: (values: Record<string, string>) => void;
  sharedVariables?: NetworkSharedVariable[];
  /**
   * Environment the stack is deployed to. Enables promoting single variables to that
   * environment's shared variables in the expert view.
   */
  networkName?: string;
  /** Secrets the stack already has; their fields may stay empty to keep them. */
  storedSecrets?: string[];
  /** Values the stack already has; an unchanged generated value is not checked again. */
  storedValues?: Record<string, string>;
}

export function EnvSchemaForm({
  registryId,
  packageId,
  version,
  values,
  onChange,
  sharedVariables = [],
  networkName,
  storedSecrets,
  storedValues,
}: EnvSchemaFormProps) {
  // A shared secret is shown masked: the server never returns its value. An empty plain
  // variable provides nothing, so its field stays the stack's own.
  const provided = providedSharedNames(sharedVariables);
  const sharedMap = Object.fromEntries(
    sharedVariables
      .filter(({ key }) => provided.has(key))
      .map(({ key, value, isSecret }) => [key, isSecret ? "••••••••" : value]),
  );
  const sources: EnvValueSources = {
    shared: provided,
    storedSecrets: new Set(storedSecrets),
    stored: storedValues,
  };
  // The expert view shows variable names, advanced fields and the share buttons.
  const [expert, setExpert] = useState(false);
  const [shareTarget, setShareTarget] = useState<EnvSchemaField | null>(null);
  const { schema, groups, isLoading, error } = useEnvSchema(
    registryId,
    packageId,
    version,
  );
  const {
    add: addSharedVariable,
    canAdd: canShare,
    isPending: isSharing,
  } = useAddSharedVariable(networkName);

  // Pre-fill defaults when schema arrives
  useEffect(() => {
    if (schema.length > 0) {
      onChange(
        Object.fromEntries(
          schema
            // Shared fields are supplied by the environment. A local value for them would win
            // over the shared one when the env config is merged, so none is kept.
            .filter((f) => sharedMap[f.name] === undefined)
            // A required switch without default starts as off, the value it shows.
            .map((f) => [
              f.name,
              values[f.name] ?? f.default ?? (f.type === "boolean" && f.required ? "false" : ""),
            ]),
        ),
      );
    }
    // Only run when schema changes
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [schema]);

  const sections = useMemo(() => groupEnvFields({ groups, fields: schema }), [groups, schema]);
  const hidden = expert ? [] : schema.filter((f) => isAdvancedField(f, groups));
  const hiddenProblems = hidden.filter(
    (f) =>
      isEnvFieldMissing(f, values[f.name], sources) ||
      envFieldError(f, values[f.name], sources) !== undefined,
  );

  const update = (name: string, val: string) =>
    onChange({ ...values, [name]: val });

  /** Tooltip for the share button, or undefined when the button shouldn't be rendered. */
  const shareHintFor = (field: EnvSchemaField): string | undefined => {
    if (!expert || sharedMap[field.name] !== undefined) return undefined;
    if (!canShare) return "Pick an environment first";
    return `Add ${field.name} to the shared variables of "${networkName}"`;
  };

  const confirmShare = () => {
    if (!shareTarget) return;
    const { name } = shareTarget;
    addSharedVariable(name, values[name] ?? "", shareTarget.secret, () => {
      // The value now comes from the environment. Dropping the local copy keeps this stack
      // following the shared variable instead of pinning today's value (explicit values win
      // over shared ones when the env config is merged).
      const rest = { ...values };
      delete rest[name];
      onChange(rest);
      setShareTarget(null);
    });
  };

  return (
    <>
      <Box sx={{ display: "flex", alignItems: "center", gap: 1, mb: 1 }}>
        <Typography variant="h6" sx={{
          fontWeight: "bold"
        }}>
          Configuration
        </Typography>
        <Tooltip title="Fields from the app version's .env.schema.yaml">
          <InfoOutlinedIcon fontSize="small" sx={{ color: "text.secondary" }} />
        </Tooltip>
        <Tooltip
          title={
            expert
              ? "Leave the expert view"
              : "Expert view: variable names and advanced settings"
          }
        >
          <IconButton
            size="small"
            onClick={() => setExpert((v) => !v)}
            color={expert ? "primary" : "default"}
            aria-pressed={expert}
            sx={{ ml: "auto" }}
          >
            <DataObjectIcon fontSize="small" />
          </IconButton>
        </Tooltip>
      </Box>

      {isLoading && (
        <Box sx={{ display: "flex", justifyContent: "center", py: 4 }}>
          <CircularProgress size={28} />
        </Box>
      )}

      {!!error && (
        <Alert severity="warning" sx={{ mb: 2 }}>
          The schema could not be loaded.
        </Alert>
      )}

      {!isLoading && !error && schema.length === 0 && (
        <Typography
          variant="body2"
          sx={{
            color: "text.secondary",
            mb: 2
          }}>
          No environment variables defined.
        </Typography>
      )}

      {!isLoading && schema.length > 0 && (
        <Box sx={{ display: "flex", flexDirection: "column", gap: 2 }}>
          {sections.map((section) => {
            const fields = section.fields.filter(
              (f) => expert || !isAdvancedField(f, groups),
            );
            if (fields.length === 0) return null;
            return (
              <Fragment key={section.id || "-"}>
                {section.label && (
                  <Box sx={{ mt: 1 }}>
                    <Typography variant="subtitle1" sx={{ fontWeight: "bold" }}>
                      {section.label}
                    </Typography>
                    {section.description && (
                      <Typography variant="body2" sx={{ color: "text.secondary" }}>
                        {section.description}
                      </Typography>
                    )}
                  </Box>
                )}
                {fields.map((field) => {
                  const shareHint = shareHintFor(field);
                  return (
                    <SchemaField
                      key={field.name}
                      field={field}
                      value={values[field.name] ?? ""}
                      onChange={(v) => update(field.name, v)}
                      sharedValue={sharedMap[field.name]}
                      showVarNames={expert}
                      sources={sources}
                      networkName={networkName}
                      shareHint={shareHint}
                      onShare={
                        shareHint && canShare ? () => setShareTarget(field) : undefined
                      }
                    />
                  );
                })}
              </Fragment>
            );
          })}

          {hiddenProblems.length > 0 ? (
            <Alert
              severity="error"
              action={
                <Button color="inherit" size="small" onClick={() => setExpert(true)}>
                  Show
                </Button>
              }
            >
              Hidden advanced settings need a valid value:{" "}
              {hiddenProblems.map((f) => f.label).join(", ")}
            </Alert>
          ) : (
            hidden.length > 0 && (
              <Typography variant="body2" sx={{ color: "text.secondary" }}>
                {hidden.length === 1
                  ? "1 advanced setting is hidden."
                  : `${hidden.length} advanced settings are hidden.`}{" "}
                <Button size="small" onClick={() => setExpert(true)}>
                  Show
                </Button>
              </Typography>
            )
          )}
        </Box>
      )}

      <Dialog
        open={shareTarget !== null}
        onClose={() => setShareTarget(null)}
        maxWidth="sm"
        fullWidth
      >
        <DialogTitle>Add to the shared variables</DialogTitle>
        <DialogContent>
          <DialogContentText>
            <strong>{shareTarget?.name}</strong> is stored as a
            {shareTarget?.secret ? " secret" : ""} shared variable of the environment{" "}
            <strong>{networkName}</strong>, and from there inherited by every stack
            in it — taking effect the next time each stack is deployed.
          </DialogContentText>
          <Box
            sx={{
              mt: 2,
              p: 1.5,
              borderRadius: 1,
              bgcolor: "grey.100",
              fontFamily: "monospace",
              fontSize: "0.8rem",
              wordBreak: "break-all",
            }}
          >
            {shareTarget?.name}=
            {shareTarget?.secret
              ? "••••••••"
              : (values[shareTarget?.name ?? ""] ?? "")}
          </Box>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setShareTarget(null)} disabled={isSharing}>
            Cancel
          </Button>
          <Button
            variant="contained"
            onClick={confirmShare}
            disabled={isSharing}
            startIcon={
              isSharing ? (
                <CircularProgress size={16} color="inherit" />
              ) : (
                <AddLinkIcon />
              )
            }
          >
            Add
          </Button>
        </DialogActions>
      </Dialog>
    </>
  );
}

/** Re-export so callers don't need to import the hook separately. */
export { useEnvSchema };
