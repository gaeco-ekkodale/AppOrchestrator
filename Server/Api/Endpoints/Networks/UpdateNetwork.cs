// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Endpoints.Networks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Networks;

public class UpdateNetworkRequest
{
    /// <summary>
    /// Name of the network to update (from route).
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The full set of shared environment variables (replace semantics), or <c>null</c> to
    /// leave them as they are.
    ///
    /// Null means unchanged, which is not a nicety: every field here replaces what is stored,
    /// so a caller that only changes the version policy would otherwise wipe the variables of
    /// every stack in the environment by not mentioning them.
    /// </summary>
    public List<EnvironmentVariableInput>? EnvironmentVariables { get; set; }

    /// <summary>
    /// Allowed version suffixes for update-channel filtering (replace semantics), or
    /// <c>null</c> to leave them as they are. An empty list removes all restrictions.
    /// </summary>
    public List<string>? AllowedVersionSuffixes { get; set; }

    /// <summary>Whether packages marked as pre-release may be installed; <c>null</c> leaves it.</summary>
    public bool? AllowPreReleases { get; set; }

    /// <summary>Refuse packages whose images have no fixed tag; <c>null</c> leaves it.</summary>
    public bool? RequireFixedImageTags { get; set; }

    /// <summary>Whether a stack may be updated to an older version; <c>null</c> leaves it.</summary>
    public bool? AllowDowngrade { get; set; }
}

public class UpdateNetworkRequestValidator : Validator<UpdateNetworkRequest>
{
    public UpdateNetworkRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty();

        RuleForEach(x => x.EnvironmentVariables!).ChildRules(ev =>
        {
            ev.RuleFor(e => e.Name).NotEmpty().MaximumLength(100);
            ev.RuleFor(e => e.Value).NotNull().When(e => !e.IsSecret)
                .WithMessage("A variable that is not secret needs a value.");
            ev.RuleFor(e => e.Value).MaximumLength(500);
        });
    }
}

/// <summary>
/// Updates an environment. Supplied fields replace what is stored; omitted ones are left alone.
///
/// Answers with more than the environment, because changing a shared variable does not change
/// anything that is already running: the containers keep the values they were started with
/// until someone redeploys them. So the response says whether the variables really moved and
/// which stacks are now out of date, and the client can offer to put that right while the user
/// is still thinking about it.
/// </summary>
public class UpdateNetwork(
    INetworkRepository networkRepository,
    IDockerProjectService dockerProjectService,
    IOperationRegistry operationRegistry,
    IValueProtector protector)
    : Endpoint<UpdateNetworkRequest, UpdateNetworkResponse, NetworkMapper>
{
    public override void Configure()
    {
        Put("networks/{name}");
        Summary(s =>
        {
            s.Summary = "Update network.";
            s.Description = "Updates the environment. Supplied fields replace what is stored; omitted fields are left unchanged. Stacks keep the variables they were started with until they are redeployed, so the response reports whether the variables changed and which stacks are affected.";
            s.Response<UpdateNetworkResponse>(200, "Network updated, with the stacks that now run outdated shared variables.");
            s.Response(400, "Validation failed.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "Network not found.");
        });
    }

    public override async Task HandleAsync(UpdateNetworkRequest req, CancellationToken ct)
    {
        var network = await networkRepository.GetByNameAsync(req.Name, ct);
        if (network is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var variablesChanged = false;

        if (req.EnvironmentVariables is { } variables)
        {
            List<EnvironmentVariable> replacement;
            try
            {
                // Only a real change counts, compared in plain text. Re-saving the same list -
                // which the settings form does whenever someone opens it and presses Save - must
                // not mark every stack as out of date, or the redeploy prompt becomes something
                // people dismiss without reading.
                (replacement, variablesChanged) = SharedVariables.Apply(
                    network.EnvironmentVariables, variables.Select(ev => ev.ToInput()), protector);
            }
            catch (ArgumentException ex)
            {
                ThrowError(ex.Message, 400);
                return;
            }

            network.EnvironmentVariables = replacement;

            if (variablesChanged)
                network.VariablesVersion++;
        }

        if (req.AllowedVersionSuffixes is { } suffixes)
        {
            network.AllowedVersionSuffixes = suffixes
                .Where(s => s is not null)
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(s => new AllowedVersionSuffix { Suffix = s })
                .ToList();
        }

        if (req.AllowPreReleases is { } allowPreReleases)
            network.AllowPreReleases = allowPreReleases;
        if (req.RequireFixedImageTags is { } requireFixedImageTags)
            network.RequireFixedImageTags = requireFixedImageTags;
        if (req.AllowDowngrade is { } allowDowngrade)
            network.AllowDowngrade = allowDowngrade;

        network.UpdatedAt = DateTime.UtcNow;

        await networkRepository.UpdateAsync(network, ct);

        await Send.OkAsync(
            new UpdateNetworkResponse
            {
                Network = Map.FromEntity(network),
                VariablesChanged = variablesChanged,
                AffectedStacks = await DescribeStacksAsync(network, ct)
            },
            ct);
    }

    /// <summary>
    /// The environment's stacks, with their live state and whether they are out of date.
    ///
    /// One Docker call for all of them: the environments people actually run have enough
    /// stacks that asking per stack would make saving a variable feel like a page load.
    /// </summary>
    private async Task<IReadOnlyList<AffectedStackDTO>> DescribeStacksAsync(
        Network network, CancellationToken ct)
    {
        if (network.Stacks.Count == 0)
            return [];

        var snapshot = await dockerProjectService.GetAllProjectStatesAsync(ct);
        var operations = operationRegistry.GetLatestByProject();

        return network.Stacks
            .OrderBy(stack => stack.StackName, StringComparer.OrdinalIgnoreCase)
            .Select(stack => new AffectedStackDTO
            {
                StackName = stack.StackName,
                DockerProjectName = stack.DockerProjectName,
                Status = StackStatusEvaluator.Evaluate(
                    snapshot.For(stack.DockerProjectName),
                    operations.GetValueOrDefault(stack.DockerProjectName)),
                IsDrifted = stack.DeployedNetworkVariablesVersion != network.VariablesVersion,
                LastDeployedAt = stack.LastDeployedAt
            })
            .ToList();
    }
}
