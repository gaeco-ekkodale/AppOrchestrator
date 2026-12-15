// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <summary>
/// Derives a stack's state from the live state of its containers.
///
/// Kept free of dependencies so the rules stay directly testable — the state shown in the UI
/// is the one thing every stack view depends on.
/// </summary>
public static class StackStatusEvaluator
{
    /// <summary>
    /// Evaluates the state of a stack.
    /// </summary>
    /// <param name="state">Live container state of the project.</param>
    /// <param name="latestOperation">
    /// The newest operation for the stack. While it runs it wins over the live container
    /// state: as compose recreates containers one by one the raw Docker view flickers between
    /// Partial and Running, which reads as instability rather than progress. Once it has
    /// finished it still decides whether an empty stack failed or was simply never deployed.
    /// </param>
    /// <returns><see cref="StackStatus.Unknown"/> when the project has no containers at all.</returns>
    public static StackStatus Evaluate(ProjectRuntimeState state, OperationDTO? latestOperation = null)
    {
        // A running operation describes the stack better than its containers do.
        if (latestOperation is { State: OperationState.Queued or OperationState.Running })
            return FromOperation(latestOperation.Kind);

        var containers = state.Services;
        var failed = latestOperation is { State: OperationState.Failed or OperationState.Interrupted };

        // Nothing deployed. If the last attempt failed, say so rather than call the stack
        // unknown - this is what keeps a stack whose first deployment broke visible and
        // explainable instead of looking like an empty shell.
        if (state.Containers.Count == 0)
            return failed ? StackStatus.Failed : StackStatus.Unknown;

        // Only finished one-shot jobs: nothing is meant to run.
        if (containers.Count == 0)
            return failed ? StackStatus.Failed : StackStatus.Stopped;

        var up = state.RunningCount;

        // A failed operation beats whatever it left behind, as long as the stack is not
        // actually up. A deploy that could not bind its port leaves the container sitting in
        // "created", which reads as Starting below - so the stack would claim to be coming up
        // forever while nothing was ever going to start it. If everything is running the
        // failure is over and the live state is the better answer.
        if (failed && up < containers.Count)
            return StackStatus.Failed;

        if (up == containers.Count)
        {
            // Everything is up — the healthchecks decide whether that is actually good news.
            if (containers.Any(c => c.State == ContainerState.Unhealthy))
                return StackStatus.Unhealthy;

            // A healthcheck still in its grace period is normal right after a deploy.
            if (containers.Any(c => c.State == ContainerState.Starting))
                return StackStatus.Starting;

            // Only say "healthy" when a healthcheck actually vouched for it. Without one,
            // "running" is the strongest honest claim — the process exists, nothing more.
            return containers.Any(c => c.State == ContainerState.Healthy)
                ? StackStatus.Healthy
                : StackStatus.Running;
        }

        if (up > 0)
            return StackStatus.Partial;

        // Nothing is up. Distinguish "coming up" from "stopped" from "crashed".
        //
        // Only Restarting counts as coming up. A container Docker created and never started is
        // not on its way anywhere: while a deploy runs the operation above already answers, so
        // reaching here in "created" means the deploy stopped and left it behind.
        if (containers.Any(c => c.State == ContainerState.Restarting))
            return StackStatus.Starting;

        if (containers.Any(c => c.State == ContainerState.Created))
            return StackStatus.Error;

        // A non-zero exit code is the difference between a stack someone stopped and one that died.
        return containers.Any(c => c.ExitCode is not null and not 0 || c.State == ContainerState.Dead)
            ? StackStatus.Error
            : StackStatus.Stopped;
    }

    /// <summary>
    /// Fills the live-state fields of a stack DTO from a project snapshot.
    /// </summary>
    /// <param name="dto">The stack to fill in.</param>
    /// <param name="state">Live container state of the project.</param>
    /// <param name="latestOperation">The newest operation for the stack, running or finished.</param>
    /// <param name="blockingOperation">The operation that holds the stack, if any.</param>
    public static void Apply(
        StackDTO dto, ProjectRuntimeState state, OperationDTO? latestOperation = null, OperationDTO? blockingOperation = null)
    {
        dto.Status = Evaluate(state, latestOperation);
        dto.ContainerCount = state.ContainerCount;
        dto.RunningContainerCount = state.RunningCount;

        // Only while there is something to read: a successful operation keeps no transcript,
        // and offering to open one would lead to an empty panel.
        dto.LastOperationId = latestOperation is { State: not OperationState.Succeeded } or { Warnings.Count: > 0 }
            ? latestOperation.Id
            : null;
        dto.LastOperationWarnings = latestOperation?.Warnings.ToList() ?? [];
        dto.ActiveOperationId = latestOperation is { State: OperationState.Queued or OperationState.Running }
            ? latestOperation.Id
            : null;
        dto.BlockingOperation = blockingOperation is null ? null : WithoutResult(blockingOperation);
    }

    private static OperationDTO WithoutResult(OperationDTO operation)
    {
        operation.Result = null;
        return operation;
    }

    /// <summary>
    /// Maps a running operation to the state it should show while it works. This is what
    /// finally puts Installing, Updating and Deleting on screen - they existed in the enum
    /// but nothing ever set them.
    /// </summary>
    private static StackStatus FromOperation(OperationKind kind) => kind switch
    {
        OperationKind.CreateStack or OperationKind.CreateCustomStack or OperationKind.CloneStack
            or OperationKind.RestoreStackAsNew
            => StackStatus.Installing,
        OperationKind.UpdateStack or OperationKind.UpdateStackCompose
            or OperationKind.RedeployStack or OperationKind.RestoreStack or OperationKind.BackupStack
            or OperationKind.BackupEnvironment or OperationKind.RestoreEnvironment
            or OperationKind.ApplyBlueprint or OperationKind.RenameStack
            => StackStatus.Updating,
        OperationKind.DeleteStack or OperationKind.DeleteStackVolumes
            => StackStatus.Deleting,
        OperationKind.StopStack
            => StackStatus.Stopping,
        // A restart is a stop the user is not interested in - what they wait for is it coming back up.
        OperationKind.StartStack or OperationKind.RestartStack
            => StackStatus.Starting,
        _ => StackStatus.Unknown
    };
}
