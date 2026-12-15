// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <inheritdoc cref="IOperationLauncher"/>
public sealed class OperationLauncher(
    IOperationRegistry registry,
    IOperationQueue queue,
    ICurrentActor actor,
    ILogger<OperationLauncher> logger)
    : IOperationLauncher
{
    public async Task<OperationDTO> LaunchAsync(
        OperationKind kind,
        string projectName,
        string? stackName,
        IOperationCommand command,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? alsoClaims = null)
    {
        var reservation = registry.Reserve(kind, projectName, stackName, actor.Name, alsoClaims);

        if (reservation.Operation is not { } operation)
            throw new InvalidOperationException(BuildConflictMessage(projectName, reservation.ConflictingOperationId));

        try
        {
            await queue.EnqueueAsync(new OperationEnvelope(operation.Id, command), ct);
        }
        catch (Exception)
        {
            // The operation was never queued, so nothing will ever complete it. Drop it, or
            // the project stays claimed until the server restarts.
            registry.Abandon(operation.Id);
            throw;
        }

        logger.LogInformation(
            "Queued operation {OperationId} ({Kind}) for stack {ProjectName}.",
            operation.Id, kind, projectName);

        return operation;
    }

    private string BuildConflictMessage(string projectName, Guid? conflictingId)
    {
        var running = conflictingId is { } id ? registry.Get(id) : null;

        if (running is { State: OperationState.Interrupted })
        {
            return $"The last operation on stack '{projectName}' was interrupted by a restart: " +
                   $"{running.Kind} (operation {running.Id}). Check the stack, then release it " +
                   $"with POST /api/operations/{running.Id}/release.";
        }

        // Name the operation that is in the way, so the caller can watch it instead of retrying blindly.
        if (running is not null)
        {
            return $"Another operation is already running for stack '{projectName}': " +
                   $"{running.Kind} (operation {running.Id}). Wait for it to finish and try again.";
        }

        return $"Another operation is already running for stack '{projectName}'. " +
               "Wait for it to finish and try again.";
    }
}
