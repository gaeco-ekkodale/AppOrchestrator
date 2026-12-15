// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using static Gaeco.AppOrchestrator.Api.Services.Stacks.StackPackage;

namespace Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;

/// <summary>
/// Deploys a stack from a registry package, for a row the endpoint already reserved.
/// </summary>
public sealed class ProvisionRegistryStackHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    DeploymentTransaction transaction,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<ProvisionRegistryStackCommand>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(
        ProvisionRegistryStackCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Fetching package");
        await deployment.ProvisionFromRegistryAsync(
            command.Request, new OperationLogProgress(context), ct);

        // The stack runs, whatever the after-deploy hooks make of it.
        await transaction.CommitAsync(command.ProjectName);
        await lifecycle.AfterDeployAsync(
            command.Request.NetworkName, command.ProjectName, command.Request.StackName,
            StackLifecycleTrigger.Created, context, ct, command.Request.PackageId);

        var stack = await stackRepository.GetAsync(command.ProjectName, ct);
        return stack is null ? null : _mapper.FromEntity(stack);
    }
}

/// <summary>
/// Deploys a custom stack, for a row the endpoint already reserved.
/// </summary>
public sealed class ProvisionCustomStackHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    DeploymentTransaction transaction,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<ProvisionCustomStackCommand>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(
        ProvisionCustomStackCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Writing workspace");
        await deployment.ProvisionCustomAsync(
            command.Request, new OperationLogProgress(context), ct);

        await transaction.CommitAsync(command.ProjectName);
        await lifecycle.AfterDeployAsync(
            command.Request.NetworkName, command.ProjectName, command.Request.StackName,
            StackLifecycleTrigger.Created, context, ct);

        var stack = await stackRepository.GetAsync(command.ProjectName, ct);
        return stack is null ? null : _mapper.FromEntity(stack);
    }
}

/// <summary>Applies a partial update to a stack and re-deploys it.</summary>
public sealed class UpdateStackHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    DeploymentTransaction transaction,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<UpdateStackCommandEnvelope>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(
        UpdateStackCommandEnvelope command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Applying update");

        var before = await stackRepository.GetAsync(command.ProjectName, ct);
        var leftNetwork = before?.NetworkName;

        var stack = await deployment.UpdateAsync(
            command.Request, new OperationLogProgress(context), ct);

        await transaction.CommitAsync(stack.DockerProjectName);

        // A stack that moved to another environment is gone from the one it left.
        if (before is not null && leftNetwork != stack.NetworkName)
            await lifecycle.AfterDeleteAsync(
                leftNetwork, command.ProjectName, before.StackName, context, ct, PackageIdOf(stack));

        // Read from the entity, not the request: a rename or a move to another environment
        // changes both, and the hooks need where the stack ended up.
        await lifecycle.AfterDeployAsync(
            stack.NetworkName, stack.DockerProjectName, stack.StackName,
            StackLifecycleTrigger.Updated, context, ct, PackageIdOf(stack));

        return _mapper.FromEntity(stack);
    }
}

/// <summary>Replaces compose content and environment of a custom stack.</summary>
public sealed class UpdateStackComposeHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    DeploymentTransaction transaction,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<UpdateStackComposeCommandEnvelope>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(
        UpdateStackComposeCommandEnvelope command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Applying compose changes");

        await deployment.UpdateComposeAsync(command.Request, new OperationLogProgress(context), ct);
        await transaction.CommitAsync(command.ProjectName);

        var stack = await stackRepository.GetAsync(command.ProjectName, ct);
        if (stack is null) return null;

        await lifecycle.AfterDeployAsync(
            stack.NetworkName, stack.DockerProjectName, stack.StackName,
            StackLifecycleTrigger.Updated, context, ct);

        return _mapper.FromEntity(stack);
    }
}

/// <summary>Removes a stack completely.</summary>
public sealed class DeleteStackHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<DeleteStackCommand>
{
    public async Task<StackDTO?> HandleAsync(
        DeleteStackCommand command, IOperationContext context, CancellationToken ct)
    {
        // Read while the row still exists - afterwards there is nothing left to say which
        // environment the stack was in, and that is what a hook needs to clean up after it.
        var stack = await stackRepository.GetAsync(command.ProjectName, ct);

        context.Report("Removing containers");
        await deployment.DeleteAsync(command.ProjectName, ct);

        if (stack is not null)
            await lifecycle.AfterDeleteAsync(
                stack.NetworkName, stack.DockerProjectName, stack.StackName, context, ct, PackageIdOf(stack));

        return null;
    }
}

/// <summary>Stops a stack and removes its volumes, keeping the stack itself.</summary>
public sealed class DeleteStackVolumesHandler(
    IDockerProjectService dockerProjectService,
    IFileService fileService)
    : IOperationHandler<DeleteStackVolumesCommand>
{
    public async Task<StackDTO?> HandleAsync(
        DeleteStackVolumesCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Stopping containers");
        await dockerProjectService.StopProjectAsync(command.ProjectName, ct);

        context.Report("Removing volumes");
        await fileService.DeleteVolumes(command.ProjectName);

        return null;
    }
}

/// <summary>
/// Re-applies a stack so it picks up the environment's current shared variables.
///
/// Its own operation kind rather than an update, because nothing about the stack's definition
/// changes - the same workspace is run again against a different environment. The user asked
/// for the variables, not for a new version.
/// </summary>
public sealed class RedeployStackHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    INetworkRepository networkRepository,
    IStackValuesService stackValues,
    IValueProtector protector,
    DeploymentTransaction transaction,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<RedeployStackCommand>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(
        RedeployStackCommand command, IOperationContext context, CancellationToken ct)
    {
        if (command.StripSharedVariablesFromEnv)
            await StripAsync(command.ProjectName, context, ct);

        context.Report("Applying shared variables");

        await deployment.RedeployAsync(
            command.ProjectName, command.ForceRecreate, new OperationLogProgress(context), ct);
        await transaction.CommitAsync(command.ProjectName);

        var stack = await stackRepository.GetAsync(command.ProjectName, ct);
        if (stack is null) return null;

        await lifecycle.AfterDeployAsync(
            stack.NetworkName, stack.DockerProjectName, stack.StackName,
            StackLifecycleTrigger.Redeployed, context, ct, PackageIdOf(stack));

        return _mapper.FromEntity(stack);
    }

    /// <summary>
    /// Clears out stack values that only repeat a shared variable with the same value, before
    /// the compose run, so the same operation both removes them and starts the containers
    /// without them. A value that differs from the shared one is the stack's own and stays.
    /// </summary>
    private async Task StripAsync(string projectName, IOperationContext context, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(projectName, ct);
        if (stack is null || string.IsNullOrWhiteSpace(stack.NetworkName)) return;

        var network = await networkRepository.GetByNameAsync(stack.NetworkName, ct);
        if (network is null) return;

        var shared = SharedVariables.Resolve(network, protector);

        var values = await stackValues.GetCurrentAsync(stack, ct);
        var removed = values
            .Where(pair => shared.TryGetValue(pair.Key, out var sharedValue) && sharedValue == pair.Value)
            .Select(pair => pair.Key)
            .ToList();

        if (removed.Count == 0) return;

        // A secret left out would keep its stored value; an empty one clears it.
        var secrets = (await stackValues.GetViewAsync(stack, ct)).SecretsSet.ToHashSet(StringComparer.Ordinal);
        foreach (var key in removed)
        {
            if (secrets.Contains(key))
                values[key] = string.Empty;
            else
                values.Remove(key);
        }

        await stackValues.RecordAsync(stack, StackRevisionReason.SharedVariablesRemoved, values, ct: ct);
        context.Log("stdout", $"Removed from the stack's values: {string.Join(", ", removed)}");
    }
}
