// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import * as yaml from "js-yaml";

// ─── Blueprint v2 ────────────────────────────────────────────────────────────
// Instance-agnostic: identifies registries by URL, not internal IDs.
// Steps allow parallel-within-step deployment across any Orchestrator instance.

export interface BlueprintApp {
  /** URL of the app registry (e.g. https://registry.example.com) */
  registryUrl: string;
  packageId: string;
  version: string;
  stackName?: string;
  /** Optional non-secret env overrides */
  env?: Record<string, string>;
}

export interface BlueprintStep {
  apps: BlueprintApp[];
}

export interface Blueprint {
  project: {
    name: string;
    network?: string;
    /** v2: deployment steps (parallel within step, sequential across steps) */
    steps?: BlueprintStep[];
    /** v1 legacy: flat apps list — imported as a single step */
    apps?: BlueprintApp[];
  };
}

/**
 * Parse YAML blueprint from text.
 * Throws if YAML is invalid.
 */
export function parseBlueprint(yamlText: string): Blueprint {
  try {
    const parsed = yaml.load(yamlText) as unknown;
    if (!parsed || typeof parsed !== "object") {
      throw new Error("A blueprint must be a YAML object");
    }
    const bp = parsed as Blueprint;
    if (!bp.project) {
      throw new Error("A blueprint must have a 'project' key");
    }
    const hasSteps = Array.isArray(bp.project.steps);
    const hasApps = Array.isArray(bp.project.apps);
    if (!hasSteps && !hasApps) {
      throw new Error("A blueprint must contain 'project.steps' or 'project.apps'");
    }
    return bp;
  } catch (err) {
    if (err instanceof yaml.YAMLException) {
      throw new Error(`Invalid YAML: ${err.message}`);
    }
    throw err;
  }
}

/**
 * Normalise blueprint to always return steps (handles v1 flat apps list).
 */
export function getBlueprintSteps(bp: Blueprint): BlueprintStep[] {
  if (Array.isArray(bp.project.steps) && bp.project.steps.length > 0) {
    return bp.project.steps;
  }
  if (Array.isArray(bp.project.apps) && bp.project.apps.length > 0) {
    return [{ apps: bp.project.apps }];
  }
  return [];
}

/**
 * Export blueprint as YAML v2 (without secrets).
 */
export function exportBlueprint(
  projectName: string,
  networkName: string | undefined,
  steps: Array<{
    apps: Array<{
      registryUrl: string;
      packageId: string;
      version: string;
      stackName?: string;
      envOverrides?: Record<string, string>;
    }>;
  }>
): string {
  const blueprint: Blueprint = {
    project: {
      name: projectName,
      ...(networkName ? { network: networkName } : {}),
      steps: steps.map((step) => ({
        apps: step.apps.map((app) => ({
          registryUrl: app.registryUrl,
          packageId: app.packageId,
          version: app.version,
          stackName: app.stackName,
          ...(app.envOverrides && Object.keys(app.envOverrides).length > 0
            ? { env: app.envOverrides }
            : {}),
        })),
      })),
    },
  };

  const yamlStr = yaml.dump(blueprint, {
    lineWidth: -1,
    noRefs: true,
  });

  return (
    "# AppOrchestrator Project Blueprint v2\n" +
    "# Carries no secrets — those are asked for in the wizard on import\n" +
    "# Works with any AppOrchestrator instance that knows the registries referenced here\n" +
    yamlStr
  );
}

/**
 * Validate blueprint structure. Returns list of error strings (empty = valid).
 */
export function validateBlueprintStructure(bp: Blueprint): string[] {
  const errors: string[] = [];

  if (!bp.project) {
    errors.push("Missing 'project' key");
    return errors;
  }

  if (!bp.project.name) {
    errors.push("Missing 'project.name'");
  }

  const steps = getBlueprintSteps(bp);
  if (steps.length === 0) {
    errors.push("A blueprint must contain at least one step with apps");
    return errors;
  }

  steps.forEach((step, stepIdx) => {
    if (!Array.isArray(step.apps) || step.apps.length === 0) {
      errors.push(`Step ${stepIdx + 1}: must contain at least one app`);
      return;
    }
    step.apps.forEach((app, appIdx) => {
      if (!app.registryUrl) errors.push(`Step ${stepIdx + 1}, app ${appIdx + 1}: missing 'registryUrl'`);
      if (!app.packageId) errors.push(`Step ${stepIdx + 1}, app ${appIdx + 1}: missing 'packageId'`);
      if (!app.version) errors.push(`Step ${stepIdx + 1}, app ${appIdx + 1}: missing 'version'`);
    });
  });

  return errors;
}
