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
/// Queues a renewal of the credentials the lifecycle hooks hand out to a stack, followed by a
/// redeploy so its containers start with them.
/// </summary>
public class RenewStackCredentials(IOperationLauncher launcher)
    : OperationEndpoint<StackRouteParams>
{
    public override void Configure()
    {
        Post("stacks/{projectName}/credentials/renew");
        Description(x => x.Accepts<StackRouteParams>());
        Summary(s =>
        {
            s.Summary = "Renew stack credentials.";
            s.Description = "Asks the lifecycle hooks for new credentials of the stack (e.g. a new client secret from the platform host), then redeploys it. Returns immediately; poll the operation for the outcome.";
            s.Response<OperationDTO>(202, "The renewal was accepted. The Location header points at the operation.");
            s.Response(400, "Route parameter projectName is invalid.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "Another operation is already running for this stack.");
        });
    }

    public override async Task HandleAsync(StackRouteParams req, CancellationToken ct)
    {
        var operation = await launcher.LaunchAsync(
            OperationKind.RenewCredentials, req.ProjectName, stackName: null, new RenewCredentialsCommand(req.ProjectName), ct);

        await SendOperationAcceptedAsync(operation, ct);
    }
}
