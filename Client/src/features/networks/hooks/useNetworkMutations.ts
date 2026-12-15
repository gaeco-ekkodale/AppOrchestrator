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
import {
  type EnvironmentVariableInput,
  NetworksService,
  type CreateNetworkRequest,
  type NetworkDTO,
  type UpdateNetworkResponse,
} from "@/api/orchestrator";
import { useToast } from "@/features/shared/contexts/ToastContext";
import { networksQueryKeys } from "@/features/networks/queries";
import { getApiErrorMessage } from "@/utils/errorMessages";

export function useCreateNetworkMutation(
  onSuccess?: (data: NetworkDTO) => void,
) {
  const queryClient = useQueryClient();
  const { showToast } = useToast();

  return useMutation({
    mutationFn: (payload: CreateNetworkRequest) =>
      NetworksService.createNetwork(payload),
    onSuccess: async (data) => {
      showToast("Environment created", "success");
      // Refetched first, so a page opened from onSuccess already finds the new environment.
      await queryClient.invalidateQueries({ queryKey: networksQueryKeys.all });
      onSuccess?.(data);
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Create failed"), "error"),
  });
}

export function useDeleteNetworkMutation(onSuccess?: () => void) {
  const queryClient = useQueryClient();
  const { showToast } = useToast();

  return useMutation({
    mutationFn: (name: string) => NetworksService.deleteNetwork(name),
    onSuccess: () => {
      showToast("Environment deleted", "success");
      queryClient.invalidateQueries({ queryKey: networksQueryKeys.all });
      onSuccess?.();
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Delete failed"), "error"),
  });
}

export function useUpdateNetworkMutation(
  onSuccess?: (data: UpdateNetworkResponse) => void,
  successMessage = "Environment saved",
) {
  const queryClient = useQueryClient();
  const { showToast } = useToast();

  return useMutation({
    // Only what is passed is changed. The server leaves out fields alone, which is what makes
    // it safe to save the version policy without resending every shared variable.
    mutationFn: ({
      name,
      ...changes
    }: {
      name: string;
      environmentVariables?: EnvironmentVariableInput[];
      allowedVersionSuffixes?: string[];
      allowPreReleases?: boolean;
      requireFixedImageTags?: boolean;
      allowDowngrade?: boolean;
    }) => NetworksService.updateNetwork(name, changes),
    onSuccess: (data) => {
      showToast(successMessage, "success");
      queryClient.invalidateQueries({ queryKey: networksQueryKeys.all });
      onSuccess?.(data);
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Save failed"), "error"),
  });
}
