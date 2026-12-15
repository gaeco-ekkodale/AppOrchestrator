// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

/// <summary>
/// Returns detailed information for one stack, including live runtime status,
/// container list, and parsed env configuration from the workspace.
/// Falls back to Docker-discovered external stacks when no database entry exists.
/// </summary>
public class GetStack(
    IStackRepository stackRepository,
    IDockerProjectService dockerProjectService,
    IStackValuesService stackValues,
    IOperationRegistry operationRegistry,
    StackLifecycleDispatcher lifecycle)
    : Endpoint<StackRouteParams, StackDetailsDTO, StackDetailsMapper>
{
    public override void Configure()
    {
        Get("stacks/{projectName}");
        Summary(s =>
        {
            s.Summary = "Get stack by project name.";
            s.Description = "Loads one stack by project name, resolves current runtime status and container list from Docker, and returns the stack's current values. Falls back to Docker-discovered external stacks when no managed DB entry exists.";
            s.Response<StackDetailsDTO>(200, "Detailed stack payload including env key-value pairs and containers.");
            s.Response(400, "Route parameter projectName is invalid.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "No stack exists for the provided project name.");
        });
    }

    public override async Task HandleAsync(StackRouteParams req, CancellationToken ct)
    {
        var projectName = req.ProjectName;

        var stack = await stackRepository.GetAsync(projectName, ct);
        var snapshot = await dockerProjectService.GetAllProjectStatesAsync(ct);

        if (stack is null)
        {
            // Not in the database — it may still exist in Docker as an externally created stack.
            if (!snapshot.Projects.ContainsKey(projectName))
            {
                await Send.NotFoundAsync(ct);
                return;
            }

            var externalDto = new StackDetailsDTO
            {
                StackName = projectName,
                DockerProjectName = projectName,
                Source = StackSource.External
            };

            StackStatusEvaluator.Apply(
                externalDto, snapshot.For(projectName), operationRegistry.GetLatestForProject(projectName),
                operationRegistry.GetActiveForProject(projectName));
            await Send.OkAsync(externalDto, ct);
            return;
        }

        // Persisted stack: enrich with live status and values.
        var dto = Map.FromEntity(stack);

        StackStatusEvaluator.Apply(
            dto,
            snapshot.For(stack.DockerProjectName),
            operationRegistry.GetLatestForProject(stack.DockerProjectName),
            operationRegistry.GetActiveForProject(stack.DockerProjectName));
        var values = await stackValues.GetViewAsync(stack, ct);
        dto.EnvConfig = values.Values;
        dto.SecretsSet = values.SecretsSet.ToList();
        dto.ComposeModified = await stackValues.IsComposeModifiedAsync(stack, ct);
        dto.CanRenewCredentials = stack is RegistryStack && lifecycle.CanRenewCredentials;

        await Send.OkAsync(dto, ct);
    }
}
