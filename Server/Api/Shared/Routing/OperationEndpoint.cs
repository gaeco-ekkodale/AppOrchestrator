// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Shared.Routing;

/// <summary>
/// Base for endpoints that hand their work to the background queue and answer 202.
///
/// Exists so every one of them replies identically: the same status, and a Location header
/// pointing at the operation. A client that follows Location keeps working as further
/// endpoints move onto the queue.
/// </summary>
/// <typeparam name="TRequest">The endpoint's request type.</typeparam>
public abstract class OperationEndpoint<TRequest> : Endpoint<TRequest, OperationDTO>
    where TRequest : notnull
{
    /// <summary>Answers 202 with the accepted operation and points Location at it.</summary>
    protected Task SendOperationAcceptedAsync(OperationDTO operation, CancellationToken ct)
    {
        HttpContext.Response.Headers.Location = $"/api/operations/{operation.Id}";
        return Send.ResponseAsync(operation, StatusCodes.Status202Accepted, ct);
    }
}
