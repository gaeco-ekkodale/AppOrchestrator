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
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Operations;

/// <summary>Route parameters for releasing an interrupted operation.</summary>
public class ReleaseOperationRequest
{
    [BindFrom("id")]
    public Guid Id { get; set; }
}

/// <summary>
/// Frees the stack of an operation that a restart interrupted, and resets what it left open.
///
/// Such a stack stays locked so nothing new runs against a half-done change. The operator
/// checks it - live state, transcript - and then either releases it or retries it
/// (<see cref="RetryOperation"/>). Releasing tells the lifecycle hooks that the deployment
/// failed, so they take back what they prepared for it.
/// </summary>
public class ReleaseOperation(IOperationRegistry registry, DeploymentTransaction transaction)
    : Endpoint<ReleaseOperationRequest, OperationDTO>
{
    public override void Configure()
    {
        Post("operations/{id}/release");
        Description(x => x.Accepts<ReleaseOperationRequest>());
        Summary(s =>
        {
            s.Summary = "Release interrupted operation.";
            s.Description = "Unlocks the stack of an operation that was interrupted by a restart and tells the lifecycle hooks that its deployments failed. Check the stack first: nothing was retried or rolled back. To finish the deployment instead, retry it.";
            s.Response<OperationDTO>(200, "The stack is released.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "This server has no record of that operation.");
            s.Response(409, "The operation was not interrupted, or is already released.");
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
            ThrowError("Only an interrupted operation that is not yet released can be released.", 409);

        await transaction.ResetAsync(req.Id);

        if (registry.ReleaseInterrupted(req.Id) != ReleaseResult.Released)
            ThrowError("Only an interrupted operation that is not yet released can be released.", 409);

        await Send.OkAsync(registry.Get(req.Id)!, ct);
    }
}
