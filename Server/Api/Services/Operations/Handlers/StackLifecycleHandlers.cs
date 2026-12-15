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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;

/// <summary>Starts every stopped container of a stack.</summary>
public sealed class StartStackHandler(IDockerProjectService dockerProjectService)
    : IOperationHandler<StartStackCommand>
{
    public async Task<StackDTO?> HandleAsync(
        StartStackCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Starting containers");
        await dockerProjectService.StartProjectAsync(command.ProjectName, ct);
        return null;
    }
}

/// <summary>Stops every running container of a stack without removing it.</summary>
public sealed class StopStackHandler(IDockerProjectService dockerProjectService)
    : IOperationHandler<StopStackCommand>
{
    public async Task<StackDTO?> HandleAsync(
        StopStackCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Stopping containers");
        await dockerProjectService.StopProjectAsync(command.ProjectName, ct);
        return null;
    }
}

/// <summary>Restarts every container of a stack.</summary>
public sealed class RestartStackHandler(IDockerProjectService dockerProjectService)
    : IOperationHandler<RestartStackCommand>
{
    public async Task<StackDTO?> HandleAsync(
        RestartStackCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Restarting containers");
        await dockerProjectService.RestartProjectAsync(command.ProjectName, ct);
        return null;
    }
}
