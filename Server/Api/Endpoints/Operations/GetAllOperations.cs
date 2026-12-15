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
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Operations;

/// <summary>Optional filter for the operation listing.</summary>
public class GetAllOperationsRequest
{
    /// <summary>Limit the result to one Docker Compose project.</summary>
    [BindFrom("projectName")]
    public string? ProjectName { get; set; }

    /// <summary>Return only operations that have not finished yet.</summary>
    [BindFrom("activeOnly")]
    public bool ActiveOnly { get; set; }
}

/// <summary>
/// Lists the operations this server currently knows about, newest first.
/// </summary>
public class GetAllOperations(IOperationRegistry registry)
    : Endpoint<GetAllOperationsRequest, List<OperationDTO>>
{
    public override void Configure()
    {
        Get("operations");
        Description(x => x.Accepts<GetAllOperationsRequest>());
        Summary(s =>
        {
            s.Summary = "List operations.";
            s.Description = "Lists queued, running and recently finished operations, newest first. Finished operations are dropped after a few minutes, so this is a progress view, not a history.";
            s.Response<List<OperationDTO>>(200, "The operations.");
            s.Response(401, "The caller is not authenticated.");
        });
    }

    public override async Task HandleAsync(GetAllOperationsRequest req, CancellationToken ct)
    {
        IEnumerable<OperationDTO> operations = registry.GetAll();

        if (!string.IsNullOrWhiteSpace(req.ProjectName))
            operations = operations.Where(o => o.ProjectName == req.ProjectName);

        if (req.ActiveOnly)
            operations = operations.Where(o => o.State is OperationState.Queued or OperationState.Running);

        await Send.OkAsync(operations.ToList(), ct);
    }
}
