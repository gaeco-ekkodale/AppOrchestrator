// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public class ProtectStackRequest : StackRouteParams
{
    public bool IsProtected { get; set; }
}

public class ProtectStackRequestValidator : StackRouteValidator<ProtectStackRequest>;

/// <summary>
/// Protects a stack from being deleted, or lifts the protection. Updating, backing up and
/// restoring stay allowed.
/// </summary>
public class ProtectStack(IStackRepository stackRepository)
    : Endpoint<ProtectStackRequest>
{
    public override void Configure()
    {
        Put("stacks/{projectName}/protection");
        Summary(s =>
        {
            s.Summary = "Protect a stack from deletion.";
            s.Description = "A protected stack cannot be deleted, nor its data, until the protection is lifted. Updates, backups and restores stay allowed.";
            s.Response(204, "The protection is set.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "No managed stack exists for the provided project name.");
        });
    }

    public override async Task HandleAsync(ProtectStackRequest req, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(req.ProjectName, ct);
        if (stack is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        stack.IsProtected = req.IsProtected;
        stack.UpdatedAt = DateTime.UtcNow;
        await stackRepository.UpdateAsync(stack, ct);
        await Send.NoContentAsync(ct);
    }
}
