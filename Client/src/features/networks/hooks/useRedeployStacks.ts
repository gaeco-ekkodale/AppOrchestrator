// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { NetworksService, OperationState, type SkippedStackDTO } from "@/api/orchestrator";
import { operationKindLabel } from "@/features/operations/operationLabels";
import { useOperationStream } from "@/features/operations/OperationStreamContext";
import { useToast } from "@/features/shared/contexts/ToastContext";
import { stacksQueryKeys } from "@/features/stacks/queries";
import { getApiErrorMessage } from "@/utils/errorMessages";
import { networksQueryKeys } from "../queries";

interface RedeployInput {
  dockerProjectNames: string[];
  includeStopped: boolean;
  stripSharedVariablesFromEnv: boolean;
}

/**
 * Re-applies the environment's shared variables to the stacks that are running without them.
 *
 * Waits for every queued redeploy rather than reporting success at the 202: the user asked for
 * their variables to take effect, and that has not happened until the containers are back. A
 * stack the server declined to queue - stopped, or busy with something else - comes back in
 * `skipped` and is reported rather than quietly dropped.
 */
export function useRedeployStacks(networkName: string) {
  const { showToast } = useToast();
  const queryClient = useQueryClient();
  const { waitForOperation } = useOperationStream();

  return useMutation({
    mutationFn: async (input: RedeployInput) => {
      const response = await NetworksService.redeployNetworkStacks(networkName, input);

      await Promise.all(
        (response.operations ?? [])
          .map((operation) => operation.operationId)
          .filter((id): id is string => !!id)
          .map((id) => waitForOperation(id)),
      );

      return response;
    },
    onSettled: () => {
      queryClient.invalidateQueries({ queryKey: networksQueryKeys.all });
      queryClient.invalidateQueries({ queryKey: stacksQueryKeys.all });
    },
    onSuccess: (response) => {
      const redeployed = response.operations?.length ?? 0;
      const skipped = response.skipped ?? [];

      showToast(
        skipped.length > 0
          ? `${redeployed} Stack(s) neu deployt, ${skipped.length} übersprungen: ${skipped.map(describeSkipped).join("; ")}`
          : `${redeployed} Stack(s) neu deployt`,
        skipped.length > 0 ? "warning" : "success",
      );
    },
    onError: (err: unknown) => showToast(getApiErrorMessage(err, "Redeploy failed"), "error"),
  });
}

/** Names the operation that holds a skipped stack, so the user knows what to resolve first. */
function describeSkipped(skipped: SkippedStackDTO): string {
  const name = skipped.dockerProjectName ?? "?";
  const blocking = skipped.blockingOperation;
  if (!blocking) return `${name} (${skipped.reason ?? "übersprungen"})`;

  const kind = operationKindLabel(blocking.kind);
  return blocking.state === OperationState.INTERRUPTED
    ? `${name} (gesperrt: ${kind} wurde unterbrochen, im Stack freigeben)`
    : `${name} (${kind} läuft noch)`;
}
