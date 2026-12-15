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
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public class ListStackOperationsRequest : StackRouteParams
{
    /// <summary>At most this many operations, newest first. Defaults to 50.</summary>
    [QueryParam]
    public int Limit { get; set; } = 50;
}

public class ListStackOperationsRequestValidator : StackRouteValidator<ListStackOperationsRequest>
{
    public ListStackOperationsRequestValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 500);
    }
}

/// <summary>The stored operation history of a stack, also of one that no longer exists.</summary>
public class ListStackOperations(
    IOperationRecordRepository records,
    IOperationRegistry registry)
    : Endpoint<ListStackOperationsRequest, List<OperationDTO>>
{
    public override void Configure()
    {
        Get("stacks/{projectName}/operations");
        Summary(s =>
        {
            s.Summary = "List the operations of a stack.";
            s.Description = "Returns the stored history of operations on this project name, newest first, including ones from before the last restart.";
            s.Response<List<OperationDTO>>(200, "Operations, newest first.");
            s.Response(400, "Route or query parameter is invalid.");
            s.Response(401, "The caller is not authenticated.");
        });
    }

    public override async Task HandleAsync(ListStackOperationsRequest req, CancellationToken ct)
    {
        var history = await records.ListForProjectAsync(req.ProjectName, req.Limit, ct);

        // The live entry wins where there is one: the stored record can lag a step behind.
        var operations = history
            .Select(r => registry.Get(r.Id) ?? OperationRecordMapper.ToDto(r, registry.ServerInstanceId))
            .OfType<OperationDTO>()
            .ToList();

        await Send.OkAsync(operations, ct);
    }
}
