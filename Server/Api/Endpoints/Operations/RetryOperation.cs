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

namespace Gaeco.AppOrchestrator.Api.Endpoints.Operations;

/// <summary>
/// Finishes the deployments an interrupted operation left open: releases it and redeploys its
/// stacks in a new operation, under the transaction id the lifecycle hooks already know.
/// </summary>
public class RetryOperation(
    IOperationRegistry registry,
    IOperationLauncher launcher,
    IOpenDeploymentRepository openDeployments)
    : OperationEndpoint<ReleaseOperationRequest>
{
    public override void Configure()
    {
        Post("operations/{id}/retry");
        Description(x => x.Accepts<ReleaseOperationRequest>());
        Summary(s =>
        {
            s.Summary = "Retry interrupted operation.";
            s.Description = "Releases an operation that was interrupted by a restart and redeploys the stacks it had started to deploy, under the same transaction id for the lifecycle hooks. Returns the new operation.";
            s.Response<OperationDTO>(202, "The retry was accepted. The Location header points at the new operation.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "This server has no record of that operation.");
            s.Response(409, "The operation was not interrupted, is already released, or left nothing to retry.");
        });
    }

    public override async Task HandleAsync(ReleaseOperationRequest req, CancellationToken ct)
    {
        var operation = registry.Get(req.Id);
        if (operation is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (operation.State != OperationState.Interrupted || operation.ReleasedAt is not null)
            ThrowError("Only an interrupted operation that is not yet released can be retried.", 409);

        var open = await openDeployments.ListByOperationAsync(req.Id, ct);
        if (open.Count == 0)
            ThrowError("The operation left no deployment to retry. Check the stack, then release it.", 409);

        if (registry.ReleaseInterrupted(req.Id) != ReleaseResult.Released)
            ThrowError("Only an interrupted operation that is not yet released can be retried.", 409);

        var retry = await launcher.LaunchAsync(
            OperationKind.ResumeDeployment, open[0].ProjectName, open[0].StackName,
            new ResumeDeploymentCommand(req.Id), ct,
            open.Skip(1).Select(d => d.ProjectName).ToList());

        await SendOperationAcceptedAsync(retry, ct);
    }
}
