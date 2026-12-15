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
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Operations;

/// <summary>Route parameters for a single operation.</summary>
public class GetOperationRequest
{
    [BindFrom("id")]
    public Guid Id { get; set; }
}

/// <summary>Rejects a malformed operation id before it reaches the registry.</summary>
public class GetOperationRequestValidator : Validator<GetOperationRequest>
{
    public GetOperationRequestValidator()
    {
        RuleFor(x => x.Id)
            .NotEmpty()
            .WithMessage("Route parameter 'id' must be a non-empty operation id.");
    }
}

/// <summary>
/// Returns the current state of one operation.
/// </summary>
public class GetOperation(IOperationRegistry registry, IOperationRecordRepository records)
    : Endpoint<GetOperationRequest, OperationDTO>
{
    public override void Configure()
    {
        Get("operations/{id}");
        Description(x => x.Accepts<GetOperationRequest>());
        Summary(s =>
        {
            s.Summary = "Get operation.";
            s.Description = "Returns the current state of a queued or finished operation. Finished operations are also read from the stored history, so they stay readable after a restart.";
            s.Response<OperationDTO>(200, "The operation.");
            s.Response(400, "Route parameter id is invalid.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "There is no record of that operation.");
        });
    }

    public override async Task HandleAsync(GetOperationRequest req, CancellationToken ct)
    {
        var operation = registry.Get(req.Id);

        if (operation is null && await records.GetAsync(req.Id, ct) is { } record)
            operation = OperationRecordMapper.ToDto(record, registry.ServerInstanceId);

        if (operation is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(operation, ct);
    }
}
