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
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

/// <summary>
/// Queues a stop of all running containers of a stack.
/// </summary>
public class StopStack(IOperationLauncher launcher)
    : OperationEndpoint<StackRouteParams>
{
    public override void Configure()
    {
        Post("stacks/{projectName}/stop");
        Description(x => x.Accepts<StackRouteParams>());
        Summary(s =>
        {
            s.Summary = "Stop stack.";
            s.Description = "Queues a stop of all running containers for the compose project identified by projectName, without removing them. Returns immediately; poll the operation for the outcome.";
            s.Response<OperationDTO>(202, "Stop was accepted. The Location header points at the operation.");
            s.Response(400, "Route parameter projectName is invalid.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "Another operation is already running for this stack.");
        });
    }

    public override async Task HandleAsync(StackRouteParams req, CancellationToken ct)
    {
        var operation = await launcher.LaunchAsync(
            OperationKind.StopStack, req.ProjectName, stackName: null, new StopStackCommand(req.ProjectName), ct);

        await SendOperationAcceptedAsync(operation, ct);
    }
}
