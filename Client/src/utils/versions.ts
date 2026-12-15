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
 * Version rules shared by the update checks. They mirror the server's VersionRules and
 * VersionCheck, so the client offers exactly the versions the server accepts.
 */

/** The part between the first "-" and any "+"; null for a final version. */
export function preReleaseOf(version: string): string | null {
  const plus = version.indexOf("+");
  const withoutBuild = plus >= 0 ? version.slice(0, plus) : version;
  const dash = withoutBuild.indexOf("-");
  return dash >= 0 ? withoutBuild.slice(dash + 1) : null;
}

/**
 * Whether a version belongs to a channel. The channel is the pre-release's leading
 * identifier ("0.9.5-dev.3" is on "dev"); the empty channel stands for final versions.
 * A leading "-" in the channel is ignored, and a channel may span identifiers ("rc.1").
 */
export function isOnChannel(version: string, channel: string): boolean {
  const pre = preReleaseOf(version)?.toLowerCase() ?? null;
  const c = channel.trim().replace(/^-+/, "").toLowerCase();
  if (c === "") return pre === null;
  return pre !== null && (pre === c || pre.startsWith(`${c}.`));
}

/** Whether an environment's allowed channels admit the version; no channels admit all. */
export function isVersionAllowed(version: string, allowedSuffixes: string[]): boolean {
  return allowedSuffixes.length === 0 || allowedSuffixes.some((s) => isOnChannel(version, s));
}

const isNumeric = (id: string) => /^\d+$/.test(id);

function compareNumeric(a: string, b: string): number {
  const x = a.replace(/^0+/, "");
  const y = b.replace(/^0+/, "");
  if (x.length !== y.length) return x.length < y.length ? -1 : 1;
  return x < y ? -1 : x > y ? 1 : 0;
}

function comparePreRelease(a: string, b: string): number {
  const x = a.split(".");
  const y = b.split(".");
  for (let i = 0; i < Math.min(x.length, y.length); i++) {
    const xNum = isNumeric(x[i]);
    const yNum = isNumeric(y[i]);
    let order: number;
    if (xNum && yNum) order = compareNumeric(x[i], y[i]);
    else if (xNum) order = -1;
    else if (yNum) order = 1;
    else order = x[i] < y[i] ? -1 : x[i] > y[i] ? 1 : 0;
    if (order !== 0) return order;
  }
  return Math.sign(x.length - y.length);
}

function coreOf(version: string): number[] {
  const plus = version.indexOf("+");
  const withoutBuild = plus >= 0 ? version.slice(0, plus) : version;
  const dash = withoutBuild.indexOf("-");
  const core = dash >= 0 ? withoutBuild.slice(0, dash) : withoutBuild;
  return core
    .replace(/^[vV]+/, "")
    .split(".")
    .map((p) => (/^\d+$/.test(p) ? Number(p) : 0));
}

/**
 * Semantic version precedence (SemVer 2.0.0, section 11): negative when a is older than b.
 * A version without pre-release comes after the same version with one; build metadata is ignored.
 */
export function compareVersions(a: string, b: string): number {
  const coreA = coreOf(a);
  const coreB = coreOf(b);
  for (let i = 0; i < Math.max(coreA.length, coreB.length); i++) {
    const x = coreA[i] ?? 0;
    const y = coreB[i] ?? 0;
    if (x !== y) return x < y ? -1 : 1;
  }

  const preA = preReleaseOf(a);
  const preB = preReleaseOf(b);
  if (preA === preB) return 0;
  if (preA === null) return 1;
  if (preB === null) return -1;
  return comparePreRelease(preA, preB);
}

/** The newest version the environment's channels admit, or undefined. */
export function newestAllowedVersion(versions: string[], allowedSuffixes: string[]): string | undefined {
  return versions
    .filter((v) => isVersionAllowed(v, allowedSuffixes))
    .reduce<string | undefined>((newest, v) => (newest === undefined || compareVersions(v, newest) > 0 ? v : newest), undefined);
}
