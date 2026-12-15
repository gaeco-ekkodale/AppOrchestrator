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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <summary>
/// The lifecycle hooks' view of an operation: every compose run asks them first, and the
/// operation's outcome is reported to them once at the end.
///
/// What was asked is stored as <see cref="OpenDeployment"/> until the end is reported, so an
/// operation interrupted by a restart can still be retried or reset.
/// </summary>
public sealed class DeploymentTransaction(
    ICurrentOperation current,
    IOpenDeploymentRepository openDeployments,
    StackLifecycleDispatcher lifecycle)
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> NoServices =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    public bool HasHooks => lifecycle.HasHooks;

    /// <summary>Asks the hooks before a compose run of <paramref name="stack"/>.</summary>
    /// <param name="services">Per compose service its labels.</param>
    /// <param name="packageFilesPath">Where the package files of the stack are unpacked.</param>
    /// <returns>Per service the variables to set in its containers.</returns>
    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> PrepareAsync(
        Stack stack, string networkName,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> services, CancellationToken ct,
        string? packageFilesPath = null)
    {
        var deploymentId = current.DeploymentId
            ?? throw new InvalidOperationException("A stack is only deployed within an operation.");

        var earlier = (await openDeployments.ListByDeploymentAsync(deploymentId, ct))
            .FirstOrDefault(d => d.ProjectName == stack.DockerProjectName);

        // Stored before the hooks are asked: a crash in between still ends in a reset for all of them.
        var entry = new OpenDeployment
        {
            DeploymentId = deploymentId,
            ProjectName = stack.DockerProjectName,
            OperationId = current.Context!.OperationId,
            StackName = stack.StackName,
            NetworkName = networkName,
            PackageId = StackPackage.PackageIdOf(stack),
            Hooks = null,
            PreparedAt = earlier?.PreparedAt ?? DateTime.UtcNow
        };
        await openDeployments.UpsertAsync(entry, ct);

        var deployment = ToDeployment(entry, services) with
        {
            PackageFilesPath = entry.PackageId is null ? null : packageFilesPath,
        };
        var (variables, participants) = await lifecycle.BeforeDeployAsync(deployment, ct);

        // A hook that took part in an earlier run of this transaction keeps hearing how it ends.
        if (earlier is null || earlier.Hooks is not null)
        {
            entry.Hooks = string.Join(',', (earlier?.Hooks?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [])
                .Union(participants, StringComparer.Ordinal));
            await openDeployments.UpsertAsync(entry, ct);
        }

        return variables;
    }

    /// <summary>The stack runs: tells its hooks now, before the operation carries on with other work.</summary>
    public async Task CommitAsync(string projectName)
    {
        if (current.DeploymentId is not { } deploymentId) return;

        foreach (var entry in await openDeployments.ListByDeploymentAsync(deploymentId, CancellationToken.None))
        {
            if (entry.ProjectName == projectName)
                await EndAsync(entry, succeeded: true);
        }
    }

    /// <summary>Reports the operation's outcome for every stack still open in it.</summary>
    public async Task CompleteAsync(bool succeeded)
    {
        if (current.DeploymentId is not { } deploymentId) return;

        foreach (var entry in await openDeployments.ListByDeploymentAsync(deploymentId, CancellationToken.None))
            await EndAsync(entry, succeeded);
    }

    /// <summary>Resets what an interrupted operation left open.</summary>
    public async Task ResetAsync(Guid operationId)
    {
        foreach (var entry in await openDeployments.ListByOperationAsync(operationId, CancellationToken.None))
            await EndAsync(entry, succeeded: false);
    }

    /// <summary>Asks the hooks for new credentials of the stack.</summary>
    public Task RenewCredentialsAsync(Stack stack, CancellationToken ct)
    {
        var deploymentId = current.DeploymentId
            ?? throw new InvalidOperationException("Credentials are only renewed within an operation.");

        return lifecycle.RenewCredentialsAsync(new StackDeployment(
            deploymentId, stack.DockerProjectName, stack.StackName, stack.NetworkName ?? string.Empty,
            StackPackage.PackageIdOf(stack), NoServices,
            new StackLifecycleDispatcher.OperationContextReporter(current.Context)), ct);
    }

    private async Task EndAsync(OpenDeployment entry, bool succeeded)
    {
        var deployment = ToDeployment(entry, NoServices);
        var participants = entry.Hooks?.Split(',', StringSplitOptions.RemoveEmptyEntries);

        if (succeeded)
            await lifecycle.DeploySucceededAsync(deployment, participants);
        else
            await lifecycle.DeployFailedAsync(deployment, participants);

        await openDeployments.DeleteAsync(entry.DeploymentId, entry.ProjectName, CancellationToken.None);
    }

    private StackDeployment ToDeployment(
        OpenDeployment entry, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> services)
        => new(entry.DeploymentId, entry.ProjectName, entry.StackName, entry.NetworkName, entry.PackageId,
            services, new StackLifecycleDispatcher.OperationContextReporter(current.Context));
}
