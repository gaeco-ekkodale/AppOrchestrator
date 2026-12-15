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
import { useToast } from "@/features/shared/contexts/ToastContext";
import { ProjectsService } from "@/api/orchestrator/services/ProjectsService";
import type { BlueprintRunItem } from "@/api/orchestrator";
import { useOperationStream } from "@/features/operations/OperationStreamContext";
import { getApiErrorMessage } from "@/utils/errorMessages";
import { exportBlueprint } from "../utils/blueprintUtils";

export interface ProjectAppConfig {
  /** Stable id: `${packageId}:${version}` */
  id: string;
  registryUrl: string;
  packageId: string;
  version: string;
  stackName: string;
  /** Values that are not secret; they become part of the blueprint. */
  env: Record<string, string>;
  /** Secrets; sent with the run, never part of the blueprint. */
  secrets: Record<string, string>;
}

export interface DeployStatus {
  id: string;
  packageId: string;
  stackName: string;
  stepIndex: number;
  status: "waiting" | "deploying" | "done" | "error" | "rolling-back" | "rolled-back";
  error?: string;
  dockerProjectName?: string;
}

const STATUS_OF_ITEM: Record<string, DeployStatus["status"]> = {
  Pending: "waiting",
  Done: "done",
  Skipped: "done",
  Failed: "error",
  RolledBack: "rolled-back",
  Removed: "rolled-back",
};

/**
 * Applies a project as blueprint run on the server.
 *
 * The server runs the steps one after the other, backs up what it updates and undoes the whole
 * run when one package fails, so the page only hands over the blueprint and shows the outcome.
 */
export function useProjectDeploy() {
  const [statuses, setStatuses] = useState<DeployStatus[]>([]);
  const [isDeploying, setIsDeploying] = useState(false);
  const { showToast } = useToast();
  const { waitForOperation } = useOperationStream();

  const showItems = (items: BlueprintRunItem[]) =>
    setStatuses((prev) =>
      prev.map((s) => {
        const item = items.find((i) => i.stackName === s.stackName);
        if (!item) return s;
        return {
          ...s,
          status: STATUS_OF_ITEM[item.state ?? "Pending"] ?? s.status,
          error: item.error ?? undefined,
          dockerProjectName: item.projectName,
        };
      }),
    );

  const deploy = async (projectName: string, networkName: string, steps: ProjectAppConfig[][]) => {
    const allApps = steps.flat();
    setIsDeploying(true);
    setStatuses(
      allApps.map((a) => ({
        id: a.id,
        packageId: a.packageId,
        stackName: a.stackName,
        stepIndex: steps.findIndex((step) => step.some((app) => app.id === a.id)),
        status: "deploying",
      })),
    );

    const blueprint = exportBlueprint(
      projectName,
      networkName,
      steps.map((step) => ({
        apps: step.map((app) => ({
          registryUrl: app.registryUrl,
          packageId: app.packageId,
          version: app.version,
          stackName: app.stackName,
          envOverrides: app.env,
        })),
      })),
    );
    const secrets = Object.fromEntries(
      allApps
        .filter((app) => Object.keys(app.secrets).length > 0)
        .map((app) => [app.stackName, app.secrets]),
    );

    let operationId: string | undefined;
    try {
      const operation = await ProjectsService.applyBlueprint(projectName, {
        name: projectName,
        blueprint,
        secrets,
        prune: false,
      });
      operationId = operation.id;
      if (operationId) await waitForOperation(operationId);
      showToast("Project deployed.", "success");
    } catch (err) {
      const message = getApiErrorMessage(err, "Deploying the project failed.");
      showToast(message, "error");
      if (!operationId)
        setStatuses((prev) => prev.map((s) => ({ ...s, status: "error", error: message })));
    }

    if (operationId) {
      try {
        const runs = await ProjectsService.listBlueprintRuns(projectName);
        const run = runs.find((r) => r.operationId === operationId);
        if (run?.items) showItems(run.items);
      } catch {
        // The toast already says how the run ended; the per-stack view is a bonus.
      }
    }

    setIsDeploying(false);
  };

  return { deploy, statuses, isDeploying };
}
