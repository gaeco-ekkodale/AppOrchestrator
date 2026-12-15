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
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

/// <summary>
/// Queues removal of a stack: its Docker resources, its workspace and its database record.
/// </summary>
public class DeleteStack(IOperationLauncher launcher, IStackRepository stackRepository)
    : OperationEndpoint<StackRouteParams>
{
    public override void Configure()
    {
        Delete("stacks/{projectName}");
        Description(x => x.Accepts<StackRouteParams>());
        Summary(s =>
        {
            s.Summary = "Delete stack.";
            s.Description = "Queues removal of all Docker containers and networks for the compose project, of the workspace directory, and of the database record if one exists. Returns immediately; the stack reports Deleting until the operation finishes.";
            s.Response<OperationDTO>(202, "Removal was accepted. The Location header points at the operation.");
            s.Response(400, "Route parameter projectName is invalid.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "Another operation is already running for this stack, or the stack is protected.");
        });
    }

    public override async Task HandleAsync(StackRouteParams req, CancellationToken ct)
    {
        if (await stackRepository.GetAsync(req.ProjectName, ct) is { IsProtected: true })
            ThrowError($"Stack '{req.ProjectName}' is protected and cannot be deleted. Lift the protection first.", 409);

        var operation = await launcher.LaunchAsync(
            OperationKind.DeleteStack,
            req.ProjectName,
            stackName: null,
            new DeleteStackCommand(req.ProjectName),
            ct);

        await SendOperationAcceptedAsync(operation, ct);
    }
}
