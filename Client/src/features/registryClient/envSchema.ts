// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/**
 * A package's `.env.schema.yaml` (env schema v2). The AppRegistry validates it on upload;
 * reading it here is lenient, so an older or slightly off schema still gives a usable form.
 */

export type EnvFieldType = "text" | "number" | "boolean" | "url" | "hostname" | "select";

const FIELD_TYPES: readonly EnvFieldType[] = ["text", "number", "boolean", "url", "hostname", "select"];

export interface EnvOption {
  value: string;
  label: string;
}

export interface EnvGroup {
  id: string;
  label: string;
  description?: string;
  /** Every field of the group is only shown in the expert view. */
  advanced: boolean;
}

export interface EnvGenerate {
  length: number;
  charset: string;
}

export interface EnvSchemaField {
  name: string;
  label: string;
  description?: string;
  type: EnvFieldType;
  required: boolean;
  /** As the container receives it: booleans as `true`/`false`, numbers in invariant notation. */
  default?: string;
  /** Masked in the form and stored encrypted; `type: password` (schema v1) counts as well. */
  secret: boolean;
  /** The server creates the value on the first install when it is left empty. */
  generate?: EnvGenerate;
  group?: string;
  /** Only shown in the expert view. */
  advanced: boolean;
  options: EnvOption[];
  min?: number;
  max?: number;
  minLength?: number;
  maxLength?: number;
  pattern?: string;
  patternMessage?: string;
}

export interface EnvSchema {
  /** Declared groups in form order; empty when the schema declares none. */
  groups: EnvGroup[];
  fields: EnvSchemaField[];
}

export const EMPTY_ENV_SCHEMA: EnvSchema = { groups: [], fields: [] };

type Raw = Record<string, unknown>;

const isRecord = (value: unknown): value is Raw =>
  typeof value === "object" && value !== null && !Array.isArray(value);

const text = (value: unknown): string | undefined =>
  value === undefined || value === null || typeof value === "object" ? undefined : String(value);

const nonEmpty = (value: unknown): string | undefined => {
  const s = text(value);
  return s === undefined || s === "" ? undefined : s;
};

const num = (value: unknown): number | undefined => {
  if (value === undefined || value === null || value === "") return undefined;
  const n = typeof value === "number" ? value : Number(value);
  return Number.isFinite(n) ? n : undefined;
};

const flag = (value: unknown): boolean => value === true || value === "true";

function parseGenerate(value: unknown): EnvGenerate | undefined {
  if (flag(value)) return { length: 32, charset: "alphanumeric" };
  if (!isRecord(value)) return undefined;
  return {
    length: num(value.length) ?? 32,
    charset: nonEmpty(value.charset) ?? "alphanumeric",
  };
}

function parseOptions(value: unknown): EnvOption[] {
  if (!Array.isArray(value)) return [];
  const options: EnvOption[] = [];
  for (const item of value) {
    const option = isRecord(item)
      ? nonEmpty(item.value) !== undefined
        ? { value: text(item.value)!, label: nonEmpty(item.label) ?? text(item.value)! }
        : undefined
      : nonEmpty(item) !== undefined
        ? { value: text(item)!, label: text(item)! }
        : undefined;
    if (option && !options.some((o) => o.value === option.value)) options.push(option);
  }
  return options;
}

function parseField(raw: Raw): EnvSchemaField | undefined {
  const name = nonEmpty(raw.name);
  if (!name) return undefined;

  const rawType = nonEmpty(raw.type)?.trim().toLowerCase();
  const type = FIELD_TYPES.find((t) => t === rawType) ?? "text";
  // `defaultValue` is the spelling of early schemas; the server still reads it.
  const rawDefault = raw.default ?? raw.defaultValue;

  return {
    name,
    label: nonEmpty(raw.label) ?? name,
    description: nonEmpty(raw.description),
    type,
    required: flag(raw.required),
    default: text(rawDefault),
    secret: flag(raw.secret) || rawType === "password",
    generate: parseGenerate(raw.generate),
    group: nonEmpty(raw.group),
    advanced: flag(raw.advanced),
    options: parseOptions(raw.options),
    min: num(raw.min),
    max: num(raw.max),
    minLength: num(raw.minLength),
    maxLength: num(raw.maxLength),
    pattern: nonEmpty(raw.pattern),
    patternMessage: nonEmpty(raw.patternMessage),
  };
}

function parseGroup(raw: unknown): EnvGroup | undefined {
  if (!isRecord(raw)) return undefined;
  const id = nonEmpty(raw.id);
  if (!id) return undefined;
  return {
    id,
    label: nonEmpty(raw.label) ?? id,
    description: nonEmpty(raw.description),
    advanced: flag(raw.advanced),
  };
}

/** Reads the parsed YAML document; anything that is not a schema gives an empty one. */
export function parseEnvSchema(document: unknown): EnvSchema {
  if (!isRecord(document)) return EMPTY_ENV_SCHEMA;

  const groups: EnvGroup[] = [];
  for (const group of Array.isArray(document.groups) ? document.groups : []) {
    const parsed = parseGroup(group);
    if (parsed && !groups.some((g) => g.id === parsed.id)) groups.push(parsed);
  }

  const fields: EnvSchemaField[] = [];
  for (const raw of Array.isArray(document.envSchema) ? document.envSchema : []) {
    const field = isRecord(raw) ? parseField(raw) : undefined;
    if (field && !fields.some((f) => f.name === field.name)) fields.push(field);
  }

  return { groups, fields };
}

/** A block of the form: the fields without a group (no heading), or one group. */
export interface EnvSection {
  /** Empty for the fields without a group. */
  id: string;
  label?: string;
  description?: string;
  /** The whole section is only shown in the expert view. */
  advanced: boolean;
  fields: EnvSchemaField[];
}

/**
 * Fields without a group first, then the groups in declared order. Without a `groups` list
 * `group` is free text and becomes the heading, in order of first use. Empty sections are left out.
 */
export function groupEnvFields(schema: EnvSchema): EnvSection[] {
  const ungrouped: EnvSection = { id: "", advanced: false, fields: [] };
  const sections = new Map<string, EnvSection>(
    schema.groups.map((g) => [
      g.id,
      { id: g.id, label: g.label, description: g.description, advanced: g.advanced, fields: [] },
    ]),
  );

  for (const field of schema.fields) {
    if (!field.group) {
      ungrouped.fields.push(field);
      continue;
    }
    let section = sections.get(field.group);
    if (!section) {
      section = { id: field.group, label: field.group, advanced: false, fields: [] };
      sections.set(field.group, section);
    }
    section.fields.push(field);
  }

  return [ungrouped, ...sections.values()].filter((s) => s.fields.length > 0);
}

/** Only shown in the expert view: the field itself or its whole group is `advanced`. */
export function isAdvancedField(field: EnvSchemaField, groups: EnvGroup[]): boolean {
  return field.advanced || groups.some((g) => g.id === field.group && g.advanced);
}

const NUMBER = /^\s*[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?\s*$/;
const HOSTNAME =
  /^(?=.{1,253}$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$/;

function matchesWhole(pattern: string, value: string): boolean {
  try {
    return new RegExp(`^(?:${pattern})$`).test(value);
  } catch {
    // .NET syntax this browser does not know; the server checks it.
    return true;
  }
}

/**
 * The problem with a non-empty value, or undefined when it passes. Same rules as the server
 * and the AppRegistry; the message never contains the value, which may be a secret.
 */
export function checkEnvValue(field: EnvSchemaField, value: string): string | undefined {
  switch (field.type) {
    case "number": {
      if (!NUMBER.test(value)) return "Not a number";
      const n = Number(value);
      if (field.min !== undefined && n < field.min) return `Must be at least ${field.min}`;
      if (field.max !== undefined && n > field.max) return `Must be at most ${field.max}`;
      return undefined;
    }
    case "boolean":
      return value === "true" || value === "false" ? undefined : "Must be true or false";
    case "url":
      try {
        return new URL(value).hostname ? undefined : "Not an absolute URL";
      } catch {
        return "Not an absolute URL";
      }
    case "hostname":
      return HOSTNAME.test(value) ? undefined : "Not a valid hostname";
    case "select":
      return field.options.some((o) => o.value === value)
        ? undefined
        : `Must be one of: ${field.options.map((o) => o.value).join(", ")}`;
    default:
      if (field.minLength !== undefined && value.length < field.minLength)
        return `Must be at least ${field.minLength} characters long`;
      if (field.maxLength !== undefined && value.length > field.maxLength)
        return `Must be at most ${field.maxLength} characters long`;
      if (field.pattern !== undefined && !matchesWhole(field.pattern, value))
        return field.patternMessage ?? `Does not match the pattern ${field.pattern}`;
      return undefined;
  }
}

/** Where a value can come from besides the form. */
export interface EnvValueSources {
  /** Names the environment's shared variables provide; these fields are not checked. */
  shared?: ReadonlySet<string>;
  /** Secrets the stack already has; an empty field keeps them. */
  storedSecrets?: ReadonlySet<string>;
  /** Values the stack already has; an unchanged generated value is not checked again. */
  stored?: Readonly<Record<string, string>>;
}

/** The problem shown at the field: a value that fails its checks. Missing values only block. */
export function envFieldError(
  field: EnvSchemaField,
  value: string | undefined,
  sources: EnvValueSources = {},
): string | undefined {
  if (!value || sources.shared?.has(field.name)) return undefined;
  if (field.generate && sources.stored?.[field.name] === value) return undefined;
  return checkEnvValue(field, value);
}

/** A required field that would stay without a value: not entered, no default, not generated. */
export function isEnvFieldMissing(
  field: EnvSchemaField,
  value: string | undefined,
  sources: EnvValueSources = {},
): boolean {
  return (
    field.required &&
    !field.generate &&
    !field.default &&
    !sources.shared?.has(field.name) &&
    !sources.storedSecrets?.has(field.name) &&
    (value ?? "").trim() === ""
  );
}

/** True when no required value is missing and every value passes its checks. */
export function isEnvSchemaValid(
  schema: EnvSchemaField[],
  values: Record<string, string>,
  sources: EnvValueSources = {},
): boolean {
  return schema.every(
    (f) =>
      !isEnvFieldMissing(f, values[f.name], sources) &&
      envFieldError(f, values[f.name], sources) === undefined,
  );
}
