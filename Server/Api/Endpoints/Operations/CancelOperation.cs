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

/// <summary>Route parameters for cancelling an operation.</summary>
public class CancelOperationRequest
{
    [BindFrom("id")]
    public Guid Id { get; set; }

    /// <summary>
    /// Ends the operation without waiting for it to stop, for one that hangs where it cannot be
    /// cancelled. Frees its stacks and tells the lifecycle hooks that its deployments failed.
    /// </summary>
    [QueryParam]
    public bool Force { get; set; }
}

/// <summary>
/// Asks a running operation to stop.
///
/// The way out of a stack that is stuck: an image pull that never finishes holds the stack's
/// single operation slot, and every other action on it is refused with 409 until it lets go.
/// Cancelling kills the compose run with its process tree and frees the slot.
///
/// Answers 202, not 204. Stopping is a request — the operation reaches <c>Canceled</c> when
/// the handler reaches its next cancellation point, and what Docker already did stays done.
/// The containers are then in whatever state the interrupted run left them, which is why the
/// stack's own state, not this response, is what to read afterwards.
/// </summary>
public class CancelOperation(IOperationRegistry registry, DeploymentTransaction transaction)
    : Endpoint<CancelOperationRequest>
{
    public override void Configure()
    {
        Delete("operations/{id}");
        Description(x => x.Accepts<CancelOperationRequest>());
        Summary(s =>
        {
            s.Summary = "Cancel operation.";
            s.Description = "Asks a queued or running operation to stop, killing the compose run it is in the middle of. Returns 202: cancellation is a request, and the operation reports Canceled once the worker gets there; a queued one ends right away. With force=true the operation ends now and frees its stacks even if its handler does not react. Read the stack afterwards - whatever Docker already did stays done.";
            s.Response<OperationDTO>(202, "Cancellation was requested.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "This server has no record of that operation.");
            s.Response(409, "The operation has already finished.");
        });
    }

    public override async Task HandleAsync(CancelOperationRequest req, CancellationToken ct)
    {
        var operation = registry.Get(req.Id);

        if (operation is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (req.Force)
        {
            if (!registry.ForceCancel(req.Id))
                ThrowError("This operation has already finished.", 409);

            // The handler will not report back; what it prepared with the hooks is taken back now.
            await transaction.ResetAsync(req.Id);
            await Send.ResponseAsync(registry.Get(req.Id) ?? operation, 202, ct);
            return;
        }

        if (!registry.RequestCancel(req.Id))
        {
            // Finished between the two calls, or before the request arrived. Either way there
            // is nothing to stop, and the outcome it already has is the honest answer.
            ThrowError("This operation has already finished.", 409);
        }

        await Send.ResponseAsync(registry.Get(req.Id) ?? operation, 202, ct);
    }
}
