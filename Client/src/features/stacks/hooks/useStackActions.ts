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
import { useNavigate } from "react-router-dom";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { StackStatus, StacksService } from "@/api/orchestrator";
import { useFollowOperation } from "@/features/operations/useFollowOperation";
import { useToast } from "@/features/shared/contexts/ToastContext";
import { markStackStatus, stacksQueryKeys } from "@/features/stacks/queries";
import { createRoute } from "@/utils/routing";
import { getApiErrorMessage } from "@/utils/errorMessages";

/**
 * Shared stack lifecycle mutations (start / stop / restart / delete / clone / renew credentials).
 * Used by both StacksPage (list) and StackDetailPage (detail).
 */
export function useStackActions(projectName?: string) {
  const {showToast} = useToast();
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const follow = useFollowOperation();

  const [busyIds, setBusyIds] = useState<Set<string>>(new Set());
  const addBusy = (id: string) => setBusyIds((prev) => new Set(prev).add(id));
  const removeBusy = (id: string) =>
    setBusyIds((prev) => {
      const next = new Set(prev);
      next.delete(id);
      return next;
    });

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: stacksQueryKeys.all });
    if (projectName)
      queryClient.invalidateQueries({
        queryKey: stacksQueryKeys.detail(projectName),
      });
  };

  const startMutation = useMutation({
    mutationFn: (id: string) => follow(StacksService.startStack(id)),
    onMutate: addBusy,
    onSettled: (_, __, id) => {
      removeBusy(id);
      // Refresh either way: a failed start can still have changed the stack.
      invalidate();
    },
    onSuccess: () => {
      showToast("Stack gestartet", "success");
      invalidate();
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Start failed"), "error"),
  });

  const stopMutation = useMutation({
    mutationFn: (id: string) => follow(StacksService.stopStack(id)),
    onMutate: addBusy,
    onSettled: (_, __, id) => {
      removeBusy(id);
      invalidate();
    },
    onSuccess: () => {
      showToast("Stack gestoppt", "success");
      invalidate();
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Stop failed"), "error"),
  });

  const restartMutation = useMutation({
    mutationFn: (id: string) => follow(StacksService.restartStack(id)),
    onMutate: addBusy,
    onSettled: (_, __, id) => {
      removeBusy(id);
      invalidate();
    },
    onSuccess: () => {
      showToast("Stack neu gestartet", "success");
      invalidate();
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Restart failed"), "error"),
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => follow(StacksService.deleteStack(id)),
    onMutate: (id: string) => {
      addBusy(id);
      // The chip says "Deleting" from the click onwards. The row itself stays until the stack
      // is actually gone - tearing containers down takes a while, and watching it happen is
      // the point of having a state at all.
      markStackStatus(queryClient, id, StackStatus.DELETING);
    },
    onSettled: (_, __, id) => {
      removeBusy(id);
      // Either way: gone if it worked, back with its real state if it did not.
      invalidate();
    },
    onSuccess: () => showToast("Stack deleted", "success"),
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Delete failed"), "error"),
  });

  const deleteVolumesMutation = useMutation({
    mutationFn: (id: string) => follow(StacksService.deleteStackVolumes(id)),
    onSettled: () => invalidate(),
    onSuccess: () => {
      showToast("Volumes deleted", "success");
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Deleting the volumes failed"), "error"),
  });

  // New credentials from the platform host, then a redeploy so the containers start with them.
  const renewCredentialsMutation = useMutation({
    mutationFn: (id: string) => follow(StacksService.renewStackCredentials(id)),
    onMutate: addBusy,
    onSettled: (_, __, id) => {
      removeBusy(id);
      invalidate();
    },
    onSuccess: () => showToast("Secret erneuert, Stack neu ausgerollt", "success"),
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Secret erneuern fehlgeschlagen"), "error"),
  });

  const cloneMutation = useMutation({
    mutationFn: ({
      projectName,
      newStackName,
      networkName,
    }: {
      projectName: string;
      newStackName?: string;
      networkName?: string;
    }) => StacksService.cloneStack(projectName, { newStackName, networkName }),
    onSuccess: (data) => {
      showToast("Stack geklont", "success");
      invalidate();
      if (data.dockerProjectName)
        navigate(createRoute(`/stacks/${data.dockerProjectName}`));
    },
    onError: (err: unknown) =>
      showToast(getApiErrorMessage(err, "Clone failed"), "error"),
  });

  const isBusyStack = (id: string) => busyIds.has(id);
  const isBusy = busyIds.size > 0;

  return {
    startMutation,
    stopMutation,
    restartMutation,
    deleteMutation,
    deleteVolumesMutation,
    cloneMutation,
    renewCredentialsMutation,
    isBusy,
    isBusyStack,
  };
}
