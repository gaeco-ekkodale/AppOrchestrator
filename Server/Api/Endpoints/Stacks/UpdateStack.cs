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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public class UpdateStackRequest : StackRouteParams
{
    public string? StackName { get; set; }

    public string? Version { get; set; }

    public Dictionary<string, string>? EnvConfig { get; set; }

    /// <summary>
    /// Reassigns the stack to a different network by name.
    /// Set to <c>""</c> (empty string) to detach the stack from its current network
    /// without assigning a new one.
    /// </summary>
    public string? NetworkName { get; set; }
}

public class UpdateStackRequestValidator : StackRouteValidator<UpdateStackRequest>
{
    public UpdateStackRequestValidator()
    {
        RuleFor(x => x.StackName).MaximumLength(200).When(x => x.StackName is not null);
        RuleFor(x => x.Version).MaximumLength(100).When(x => x.Version is not null);
        RuleFor(x => x.EnvConfig)
            .Must(env => env!.All(kv => !string.IsNullOrWhiteSpace(kv.Key)))
            .WithMessage("EnvConfig keys must be non-empty strings.")
            .Must(env => env!.All(kv => kv.Key.Length <= 100))
            .WithMessage("EnvConfig keys must be at most 100 characters long.")
            .Must(env => env!.All(kv => kv.Value.Length <= 500))
            .WithMessage("EnvConfig values must be at most 500 characters long.")
            .When(x => x.EnvConfig is not null);
        // Present means "move it there", so an empty one is a mistake rather than a way to
        // detach a stack from its environment.
        RuleFor(x => x.NetworkName).NotEmpty().MaximumLength(100).When(x => x.NetworkName is not null);
    }
}

/// <summary>
/// Queues a partial update of a stack: rename, version bump, environment or network change.
///
/// Everything that can be decided without Docker is decided here — the stack exists, at least
/// one field changes, the version is a registry stack's to change and lies inside the network's
/// release channel, and the new name is free. Only then is the work queued, so a mistake is an
/// immediate 400/404/409 rather than a failure the user has to go read a log for.
/// </summary>
public class UpdateStackEndpoint(
    IOperationLauncher launcher,
    INetworkRepository networkRepository,
    IStackRepository stackRepository,
    IValuesCompletenessCheck completeness,
    IVersionRulesCheck versionRules,
    IAppRegistryRepository registryRepository)
    : OperationEndpoint<UpdateStackRequest>
{
    public override void Configure()
    {
        Put("stacks/{projectName}");
        Summary(s =>
        {
            s.Summary = "Update stack.";
            s.Description = "Validates a partial update and queues it. A version update fetches a new compose file from the linked registry and applies it with backup handling. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.";
            s.Response<OperationDTO>(202, "Update was accepted. The Location header points at the operation.");
            s.Response(400, "No supported fields were provided, a custom stack attempted a version update, or the version is outside the network's release channel.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "Stack was not found.");
            s.Response(409, "The new name is taken, or another operation is already running for this stack.");
        });
    }

    public override async Task HandleAsync(UpdateStackRequest req, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(req.ProjectName, ct);
        if (stack is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (req.StackName is null && req.Version is null && req.EnvConfig is null && req.NetworkName is null)
            ThrowError("At least one of stackName, version, envConfig or networkName must be provided.", 400);

        if (req.Version is not null && stack is not RegistryStack)
            ThrowError("This stack is not linked to a registry, so it has no version to update.", 400);

        await EnsureEnvironmentAcceptsUpdateAsync(req, stack, ct);
        await EnsureNewNameIsFreeAsync(req, stack, ct);

        if (req.Version is not null || req.EnvConfig is not null)
        {
            var problems = await completeness.CheckAsync(
                stack, req.Version, req.EnvConfig, req.NetworkName ?? stack.NetworkName ?? "", ct);
            if (problems.HasProblems)
                ThrowError(MissingValues.Describe(stack.StackName, problems), 400);
        }

        var operation = await launcher.LaunchAsync(
            OperationKind.UpdateStack,
            stack.DockerProjectName,
            stack.StackName,
            new UpdateStackCommandEnvelope(
                stack.DockerProjectName,
                new UpdateStackCommand(
                    req.ProjectName, req.StackName, req.Version, req.EnvConfig, req.NetworkName)),
            ct,
            NewProjectName(req, stack) is { } moved ? [moved] : null);

        await SendOperationAcceptedAsync(operation, ct);
    }

    /// <summary>
    /// Refuses an environment that does not exist, and a version its release channel does not
    /// allow.
    ///
    /// The environment is checked on every update, not only on a version change: moving a
    /// stack somewhere that does not exist would otherwise fail as a foreign key violation
    /// once the update had already started tearing the old project down.
    /// </summary>
    private async Task EnsureEnvironmentAcceptsUpdateAsync(
        UpdateStackRequest req, Stack stack, CancellationToken ct)
    {
        // The new environment when the assignment changes, otherwise the current one.
        var effectiveNetworkName = req.NetworkName ?? stack.NetworkName;
        if (string.IsNullOrWhiteSpace(effectiveNetworkName))
            ThrowError("This stack has no environment. Provide NetworkName.", 400);

        var network = await networkRepository.GetByNameAsync(effectiveNetworkName, ct);
        if (network is null)
            ThrowError($"Environment '{effectiveNetworkName}' does not exist.", 400);

        if (req.Version is null || stack is not RegistryStack registryStack)
            return;

        var registry = await registryRepository.GetByIdAsync(registryStack.AppRegistryId, ct);
        if (registry is null)
            ThrowError("The stack's registry no longer exists.", 400);

        if (await versionRules.FindViolationAsync(
                network, registry, registryStack.PackageId, req.Version, registryStack.PackageVersion, ct) is { } violation)
            ThrowError(violation, 400);
    }

    /// <summary>
    /// Refuses a rename that would collide. The project name is derived from stack name and
    /// network, so either field can cause the collision.
    /// </summary>
    private async Task EnsureNewNameIsFreeAsync(UpdateStackRequest req, Stack stack, CancellationToken ct)
    {
        if (NewProjectName(req, stack) is { } newProjectName &&
            await stackRepository.GetAsync(newProjectName, ct) is not null)
            ThrowError($"A stack '{newProjectName}' already exists in '{req.NetworkName}'.", 409);
    }

    /// <summary>The id the stack gets when it moves to another environment; <c>null</c> when it stays.</summary>
    private static string? NewProjectName(UpdateStackRequest req, Stack stack)
        => req.NetworkName is not null && req.NetworkName != stack.NetworkName
            ? ProjectName.FromStackName(ProjectName.SlugOf(stack.DockerProjectName, stack.NetworkName), req.NetworkName)
            : null;
}
