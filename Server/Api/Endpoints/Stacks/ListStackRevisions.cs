// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

/// <summary>One change of a stack's values.</summary>
public class StackRevisionDTO
{
    /// <summary>Counts up per stack, starting at 1. The highest number is in effect.</summary>
    public int Number { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Who made the change, when known.</summary>
    public string? CreatedBy { get; set; }

    /// <summary>What caused the change.</summary>
    public StackRevisionReason Reason { get; set; }

    /// <summary>Package version in effect with this revision; empty for custom stacks.</summary>
    public string? PackageVersion { get; set; }

    /// <summary>The stack's values that are not secret, as of this revision.</summary>
    public Dictionary<string, string> Values { get; set; } = [];

    /// <summary>Names of the secrets that had a value.</summary>
    public List<string> SecretsSet { get; set; } = [];
}

/// <summary>Lists the history of a stack's values, newest first.</summary>
public class ListStackRevisions(
    IStackRepository stackRepository,
    IStackValuesService stackValues)
    : Endpoint<StackRouteParams, List<StackRevisionDTO>>
{
    public override void Configure()
    {
        Get("stacks/{projectName}/revisions");
        Summary(s =>
        {
            s.Summary = "List the revisions of a stack's values.";
            s.Description = "Every install, update and change of values records a revision. The newest one is in effect.";
            s.Response<List<StackRevisionDTO>>(200, "Revisions, newest first.");
            s.Response(400, "Route parameter projectName is invalid.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "No managed stack exists for the provided project name.");
        });
    }

    public override async Task HandleAsync(StackRouteParams req, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(req.ProjectName, ct);
        if (stack is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var revisions = await stackValues.ListAsync(stack, ct);
        await Send.OkAsync(revisions.Select(r =>
        {
            var view = StackValuesService.View(r);
            return new StackRevisionDTO
            {
                Number = r.Number,
                CreatedAt = r.CreatedAt,
                CreatedBy = r.CreatedBy,
                Reason = r.Reason,
                PackageVersion = r.PackageVersion,
                Values = view.Values,
                SecretsSet = view.SecretsSet.ToList()
            };
        }).ToList(), ct);
    }
}
