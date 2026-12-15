// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {useNetworks} from "./useNetworks";
import {useUpdateNetworkMutation} from "./useNetworkMutations";
import {
  getSharedVariablesForNetwork,
  toNetworkEnvironmentVariables,
} from "@/features/networks/sharedVariables";

/**
 * Promotes a single variable to the shared variables of one network.
 *
 * The variables are replaced as a whole, so the current ones are read from the cached network
 * and sent back together with the new entry; stored secrets go without value and keep theirs.
 */
export function useAddSharedVariable(networkName?: string) {
  const {networks} = useNetworks();
  const network = networks.find((n) => n.name === (networkName ?? "").trim());

  const mutation = useUpdateNetworkMutation(
    undefined,
    "Variable added to the shared variables",
  );

  const add = (key: string, value: string, isSecret: boolean, onAdded?: () => void) => {
    const trimmedKey = key.trim();
    if (!network?.name || !trimmedKey) return;

    const others = getSharedVariablesForNetwork(network).filter((v) => v.key !== trimmedKey);

    mutation.mutate(
      {
        name: network.name,
        environmentVariables: toNetworkEnvironmentVariables([
          ...others,
          {key: trimmedKey, value, isSecret},
        ]),
      },
      {onSuccess: () => onAdded?.()},
    );
  };

  return {
    add,
    /** False while no environment is selected — nothing to add the variable to. */
    canAdd: !!network?.name,
    isPending: mutation.isPending,
  };
}
