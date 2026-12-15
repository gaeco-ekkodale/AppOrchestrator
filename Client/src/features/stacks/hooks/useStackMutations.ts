// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  StackStatus,
  StacksService,
  type CreateCustomStackRequest,
  type CreateStackRequest,
  type OperationDTO,
  type StackDTO,
  type UpdateStackComposeRequest,
  type UpdateStackRequest,
} from "@/api/orchestrator";
import { useToast } from "@/features/shared/contexts/ToastContext";
import { useFollowOperation } from "@/features/operations/useFollowOperation";
import { markStackStatus, stacksQueryKeys } from "@/features/stacks/queries";
import { successToast } from "@/features/operations/warnings";
import { getApiErrorMessage } from "@/utils/errorMessages";

/**
 * Starts a deployment.
 *
 * The endpoint answers as soon as the stack is reserved, so what comes back is the queued
 * operation, not a finished stack. The caller navigates to the stack straight away and the
 * detail page shows the progress and, if it fails, the reason.
 */
export function useCreateStackMutation(
  onAccepted?: (operation: OperationDTO) => void,
) {
  const queryClient = useQueryClient();
  const { showToast } = useToast();

  return useMutation({
    mutationFn: (payload: CreateStackRequest) =>
      StacksService.createStack(payload),
    onSuccess: (operation) => {
      showToast("Deployment gestartet", "info");
      queryClient.invalidateQueries({ queryKey: stacksQueryKeys.all });
      onAccepted?.(operation);
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Deployment failed"), "error"),
  });
}

/** Starts a deployment from pasted compose content. See useCreateStackMutation. */
export function useCreateCustomStackMutation(
  onAccepted?: (operation: OperationDTO) => void,
) {
  const queryClient = useQueryClient();
  const { showToast } = useToast();

  return useMutation({
    mutationFn: (payload: CreateCustomStackRequest) =>
      StacksService.createCustomStack(payload),
    onSuccess: (operation) => {
      showToast("Deployment gestartet", "info");
      queryClient.invalidateQueries({ queryKey: stacksQueryKeys.all });
      onAccepted?.(operation);
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Deployment failed"), "error"),
  });
}

/**
 * Applies an update and follows it to the end.
 *
 * The endpoint answers as soon as the update is accepted, but a caller that renames a stack
 * needs the new project name to navigate to — and nobody wants "Stack aktualisiert" while
 * compose is still running. So the mutation follows the operation and hands back its result.
 *
 * That is not a reason to make the user wait with it: the stack goes to `Updating` on the
 * spot, so whoever started it can close the dialog and watch the chip instead of a spinner.
 */
export function useUpdateStackMutation(
  projectName: string,
  onSuccess?: (stack: StackDTO) => void,
) {
  const queryClient = useQueryClient();
  const { showToast } = useToast();
  const follow = useFollowOperation();

  return useMutation({
    mutationFn: (payload: UpdateStackRequest) =>
      follow(StacksService.updateStackEndpoint(projectName, payload)),
    onMutate: () => markStackStatus(queryClient, projectName, StackStatus.UPDATING),
    onSettled: () => {
      // Refresh either way: a failed update can still have changed the stack.
      queryClient.invalidateQueries({ queryKey: stacksQueryKeys.all });
      queryClient.invalidateQueries({
        queryKey: stacksQueryKeys.detail(projectName),
      });
    },
    onSuccess: (operation) => {
      showToast(...successToast("Stack aktualisiert", operation));
      if (operation.result) onSuccess?.(operation.result);
    },
    onError: (err: unknown) => {
      showToast(getApiErrorMessage(err, "Update failed"), "error");
    },
  });
}

/** Replaces compose and env, and waits for the re-deploy. See useUpdateStackMutation. */
export function useUpdateStackComposeMutation(
  projectName: string,
  onSuccess?: (stack: StackDTO) => void,
) {
  const queryClient = useQueryClient();
  const { showToast } = useToast();
  const follow = useFollowOperation();

  return useMutation({
    mutationFn: (payload: UpdateStackComposeRequest) =>
      follow(StacksService.updateStackComposeEndpoint(projectName, payload)),
    onMutate: () => markStackStatus(queryClient, projectName, StackStatus.UPDATING),
    onSettled: () => {
      queryClient.invalidateQueries({ queryKey: stacksQueryKeys.all });
      queryClient.invalidateQueries({
        queryKey: stacksQueryKeys.detail(projectName),
      });
      queryClient.invalidateQueries({
        queryKey: [...stacksQueryKeys.detail(projectName), "compose"],
      });
    },
    onSuccess: (operation) => {
      showToast(...successToast("Stack aktualisiert", operation));
      if (operation.result) onSuccess?.(operation.result);
    },
    onError: (err: unknown) => {
      showToast(getApiErrorMessage(err, "Update failed"), "error");
    },
  });
}

export function useStackCompose(projectName: string, enabled = true) {
  return useQuery({
    queryKey: [...stacksQueryKeys.detail(projectName), "compose"],
    queryFn: () => StacksService.getCompose(projectName),
    enabled: !!projectName && enabled,
  });
}
