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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

/// <summary>
/// Returns all stack overviews, combining persisted database entries with stacks
/// discovered live from the Docker daemon that have no database record yet.
/// </summary>
public class GetAllStacks(
    IStackRepository stackRepository,
    IDockerProjectService dockerProjectService,
    IOperationRegistry operationRegistry)
    : EndpointWithoutRequest<IEnumerable<StackDTO>, StackMapper>
{
    public override void Configure()
    {
        Get("stacks");
        Summary(s =>
        {
            s.Summary = "List stacks.";
            s.Description = "Returns persisted stacks enriched with live Docker status. Additionally includes Docker-discovered stacks that have no database record, reported as External source.";
            s.Response<IEnumerable<StackDTO>>(200, "Stack list including persisted metadata and live status.");
            s.Response(401, "The caller is not authenticated.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var stacks = await stackRepository.ListAsync(ct);

        // A single Docker call covers every project, persisted or not.
        var snapshot = await dockerProjectService.GetAllProjectStatesAsync(ct);
        var operations = operationRegistry.GetLatestByProject();

        var result = stacks.Select(stack =>
        {
            var dto = Map.FromEntity(stack);
            StackStatusEvaluator.Apply(
                dto,
                snapshot.For(stack.DockerProjectName),
                operations.GetValueOrDefault(stack.DockerProjectName),
                operationRegistry.GetActiveForProject(stack.DockerProjectName));
            return dto;
        }).ToList();

        // Stacks that exist in Docker but have no database record.
        var dbProjectNames = stacks.Select(s => s.DockerProjectName).ToHashSet(StringComparer.Ordinal);

        foreach (var (projectName, state) in snapshot.Projects.Where(p => !dbProjectNames.Contains(p.Key)))
        {
            var dto = new StackDTO
            {
                StackName = projectName,
                DockerProjectName = projectName,
                Source = StackSource.External
            };

            StackStatusEvaluator.Apply(
                dto, state, operations.GetValueOrDefault(projectName), operationRegistry.GetActiveForProject(projectName));
            result.Add(dto);
        }

        await Send.OkAsync(result.OrderBy(x => x.StackName, StringComparer.OrdinalIgnoreCase), ct);
    }
}
