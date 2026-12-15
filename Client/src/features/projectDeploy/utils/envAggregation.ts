// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {
  envFieldError,
  isEnvFieldMissing,
  type EnvSchemaField,
} from "@/features/registryClient/envSchema";

/** A field one or more apps need a value for; rendered from the first app's definition. */
export interface AggregatedField {
  field: EnvSchemaField;
  /** The field as each app declares it; a value has to pass all of them. */
  definitions: EnvSchemaField[];
  appliesTo: string[]; // list of packageIds that need this field
}

/**
 * Aggregates env schemas from multiple apps.
 * Deduplicates fields by name; a field appears once if it is required and nothing else
 * provides a value: no default, not generated, not in shared vars.
 * The appliesTo list shows which packages need this field.
 */
export function aggregateEnvSchemas(
  appSchemas: Record<
    string,
    { schema: EnvSchemaField[]; packageId: string }
  >,
  sharedVarKeys: Set<string>
): AggregatedField[] {
  const fieldsMap = new Map<string, AggregatedField>();

  for (const [, { schema, packageId }] of Object.entries(appSchemas)) {
    for (const field of schema) {
      if (!isEnvFieldMissing(field, "", { shared: sharedVarKeys })) continue;

      const existing = fieldsMap.get(field.name);
      if (existing) {
        existing.definitions.push(field);
        if (!existing.appliesTo.includes(packageId)) existing.appliesTo.push(packageId);
      } else {
        fieldsMap.set(field.name, { field, definitions: [field], appliesTo: [packageId] });
      }
    }
  }

  return Array.from(fieldsMap.values()).sort((a, b) =>
    a.field.name.localeCompare(b.field.name)
  );
}

/** The first problem of the value against any app's definition. */
export function aggregatedFieldError(
  aggregated: AggregatedField,
  value: string | undefined,
): string | undefined {
  for (const definition of aggregated.definitions) {
    const error = envFieldError(definition, value);
    if (error) return error;
  }
  return undefined;
}

/**
 * True when every value entered passes its checks. Empty fields are left to the server: a
 * stack the project already has may keep the value it was deployed with.
 */
export function areAggregatedValuesValid(
  fields: AggregatedField[],
  values: Record<string, string>,
): boolean {
  return fields.every((f) => aggregatedFieldError(f, values[f.field.name]) === undefined);
}

/**
 * For each app, pre-fill all env vars that have defaults or are in shared vars.
 * The caller only needs to provide values for the aggregated "secret" fields.
 */
export function buildCompleteEnvConfig(
  appSchemas: Record<
    string,
    { schema: EnvSchemaField[]; packageId: string }
  >,
  secretValues: Record<string, string>,
  networkSharedVars: Record<string, string>
): Record<string, Record<string, string>> {
  const result: Record<string, Record<string, string>> = {};

  for (const [, { schema, packageId }] of Object.entries(appSchemas)) {
    const appEnv: Record<string, string> = { ...networkSharedVars };

    for (const field of schema) {
      const fieldName = field.name;

      // Use secret value if provided (highest priority)
      if (secretValues[fieldName]) {
        appEnv[fieldName] = secretValues[fieldName];
        continue;
      }

      // If already in network shared vars, keep it (don't override with default)
      if (networkSharedVars[fieldName]) {
        continue;
      }

      // Use default if available and not in shared vars
      if (field.default !== undefined && field.default !== null) {
        appEnv[fieldName] = String(field.default);
        continue;
      }

      // Otherwise leave empty — optional field with no default
    }

    result[packageId] = appEnv;
  }

  return result;
}
