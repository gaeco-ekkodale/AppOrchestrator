// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>Backs up every stack of an environment at once, and restores such a set as one transaction.</summary>
public interface IEnvironmentBackups
{
    /// <summary>Project names a backup of this environment has to lock.</summary>
    Task<IReadOnlyList<string>> StacksOfAsync(string networkName, CancellationToken ct = default);

    Task<BackupSetManifest> CaptureAsync(string networkName, BackupReason reason, CancellationToken ct = default);

    /// <summary>Project names a restore of the set into <paramref name="targetNetwork"/> has to lock.</summary>
    Task<IReadOnlyList<string>> ProjectsTouchedByRestoreAsync(BackupSetManifest set, string targetNetwork, CancellationToken ct = default);

    /// <exception cref="RestoreRefusedException">The restore cannot go ahead.</exception>
    Task CheckRestoreAsync(BackupSetManifest set, EnvironmentRestoreRequest request, CancellationToken ct = default);

    /// <summary>
    /// Restores every stack of the set. If one step fails, everything is put back as it was:
    /// new stacks are removed, existing ones restored from their safety backup, the
    /// environment's variables reset, and an environment created for the restore deleted.
    /// </summary>
    Task RestoreAsync(BackupSetManifest set, EnvironmentRestoreRequest request, CancellationToken ct = default);
}

/// <summary>Where and with which secrets an environment backup is restored.</summary>
/// <param name="TargetNetwork">Environment to restore into; created if it does not exist.</param>
/// <param name="StackSecrets">Secrets per stack name. Stacks restored in place keep theirs unless given.</param>
/// <param name="SharedSecrets">Values of the environment's secret variables, which the set does not contain.</param>
public sealed record EnvironmentRestoreRequest(
    string TargetNetwork,
    IReadOnlyDictionary<string, Dictionary<string, string>> StackSecrets,
    IReadOnlyDictionary<string, string> SharedSecrets);

/// <inheritdoc cref="IEnvironmentBackups"/>
public class EnvironmentBackups(
    BackupStore store,
    IStackBackups stackBackups,
    IRestoreAsNew restoreAsNew,
    IStackRepository stackRepository,
    INetworkRepository networkRepository,
    IDockerProjectService docker,
    IDockerNetworkService dockerNetworks,
    IComposeOperationExecutor composeExecutor,
    IFileService fileService,
    IValueProtector protector,
    ICurrentActor actor,
    ILogger<EnvironmentBackups> logger)
    : IEnvironmentBackups
{
    private static readonly TimeSpan RollbackTimeout = TimeSpan.FromMinutes(30);

    public async Task<IReadOnlyList<string>> StacksOfAsync(string networkName, CancellationToken ct = default)
        => (await MembersOfAsync(networkName, ct)).Select(s => s.DockerProjectName).ToList();

    public async Task<BackupSetManifest> CaptureAsync(string networkName, BackupReason reason, CancellationToken ct = default)
    {
        var network = await networkRepository.GetByNameAsync(networkName, ct)
            ?? throw new KeyNotFoundException($"Environment '{networkName}' was not found.");
        var stacks = await MembersOfAsync(networkName, ct);
        var setId = BackupStore.NewId(DateTime.UtcNow);

        // Everything stops before anything is copied, so the copies are of one moment:
        // a broker and the databases that consumed its messages must match.
        var snapshot = await docker.GetAllProjectStatesAsync(ct);
        var running = stacks.Where(s => snapshot.For(s.DockerProjectName).RunningCount > 0).ToList();
        foreach (var stack in Enumerable.Reverse(running))
            await docker.StopProjectAsync(stack.DockerProjectName, ct);

        var captured = new List<BackupManifest>();
        try
        {
            foreach (var stack in stacks)
                captured.Add(await stackBackups.CaptureAsync(stack, reason, StopMode.AlreadyStopped, setId, ct));
        }
        catch
        {
            foreach (var manifest in captured)
                store.Delete(manifest.ProjectName, manifest.Id);
            throw;
        }
        finally
        {
            foreach (var stack in running)
            {
                try
                {
                    await docker.StartProjectAsync(stack.DockerProjectName, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Could not start {Project} again after the environment backup.", stack.DockerProjectName);
                }
            }
        }

        var set = new BackupSetManifest
        {
            Id = setId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = actor.Name,
            Reason = reason,
            NetworkName = networkName,
            SharedVariables = network.EnvironmentVariables
                .Select(v => new BackupSetVariable(v.Name, v.IsSecret ? null : v.Value, v.IsSecret))
                .ToList(),
            AllowedVersionSuffixes = network.AllowedVersionSuffixes.Select(s => s.Suffix).ToList(),
            Members = captured
                .Select((m, i) => new BackupSetMember(m.ProjectName, m.StackName, m.Id, i))
                .ToList()
        };

        await store.CommitSetAsync(set, ct);
        await store.ApplySetRetentionAsync(networkName, CancellationToken.None);
        logger.LogInformation("Backed up environment {Network} as {Id} ({Count} stacks).", networkName, setId, captured.Count);
        return set;
    }

    public async Task<IReadOnlyList<string>> ProjectsTouchedByRestoreAsync(
        BackupSetManifest set, string targetNetwork, CancellationToken ct = default)
        => set.Members.Select(m => ProjectName.FromStackName(m.StackName, targetNetwork))
            .Concat(await StacksOfAsync(targetNetwork, ct))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    public async Task CheckRestoreAsync(BackupSetManifest set, EnvironmentRestoreRequest request, CancellationToken ct = default)
        => await PlanAsync(set, request, ct);

    public async Task RestoreAsync(BackupSetManifest set, EnvironmentRestoreRequest request, CancellationToken ct = default)
    {
        var plan = await PlanAsync(set, request, ct);
        var target = request.TargetNetwork;

        var createdNetwork = false;
        List<EnvironmentVariable>? previousVariables = null;
        var safetyBackups = new List<(Stack Stack, BackupManifest Safety)>();
        var newStacks = new List<string>();

        try
        {
            // The environment first: the stacks' compose runs read its variables.
            var network = await networkRepository.GetByNameAsync(target, ct);
            if (network is null)
            {
                if (!await dockerNetworks.ExistsAsync(target, ct))
                    await dockerNetworks.CreateNetworkAsync(target, ct);
                await networkRepository.AddAsync(plan.Network, ct);
                createdNetwork = true;
            }
            else
            {
                previousVariables = network.EnvironmentVariables.Select(Copy).ToList();
                network.EnvironmentVariables = plan.Network.EnvironmentVariables;
                network.VariablesVersion++;
                network.UpdatedAt = DateTime.UtcNow;
                await networkRepository.UpdateAsync(network, ct);
            }

            // Safety backups of the stacks that get overwritten; this also stops them.
            foreach (var step in plan.Steps.Where(s => s.Existing is not null))
                safetyBackups.Add((step.Existing!, await stackBackups.CaptureAsync(
                    step.Existing!, BackupReason.BeforeRestore, StopMode.StopAndLeaveStopped, ct: ct)));

            foreach (var step in plan.Steps)
            {
                if (step.Existing is not null)
                {
                    await stackBackups.RestoreInPlaceAsync(step.Existing, step.Backup, RestoreMode.Full, step.Secrets, ct);
                }
                else
                {
                    newStacks.Add(step.ProjectName);
                    await restoreAsNew.CreateFromBackupAsync(step.Backup, step.Member.StackName, target, step.Registry, step.Secrets, ct);
                }
            }

            foreach (var step in plan.Steps)
                await composeExecutor.ExecuteUpAsync(
                    fileService.GetInternalWorkspacePath(step.ProjectName), step.ProjectName, target,
                    "up -d (environment restore)", ct: ct);

            logger.LogInformation("Restored environment backup {Id} into {Network}.", set.Id, target);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Restoring environment backup {Id} into {Network} failed - putting everything back.", set.Id, target);
            await RollBackAsync(target, createdNetwork, previousVariables, safetyBackups, newStacks);
            throw;
        }
    }

    private async Task RollBackAsync(
        string target,
        bool createdNetwork,
        List<EnvironmentVariable>? previousVariables,
        List<(Stack Stack, BackupManifest Safety)> safetyBackups,
        List<string> newStacks)
    {
        using var cts = new CancellationTokenSource(RollbackTimeout);
        var ct = cts.Token;

        foreach (var project in Enumerable.Reverse(newStacks))
            await restoreAsNew.RemoveAsync(project);

        try
        {
            if (createdNetwork)
            {
                await networkRepository.DeleteAsync(target, ct);
                await dockerNetworks.DeleteNetworkAsync(target, ct);
            }
            else if (previousVariables is not null && await networkRepository.GetByNameAsync(target, ct) is { } network)
            {
                network.EnvironmentVariables = previousVariables;
                network.VariablesVersion++;
                await networkRepository.UpdateAsync(network, ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not reset environment {Network} after a failed restore.", target);
        }

        foreach (var (stack, safety) in safetyBackups)
        {
            try
            {
                await docker.StopProjectAsync(stack.DockerProjectName, ct);
                await stackBackups.RestoreInPlaceAsync(stack, safety, RestoreMode.Full, ct: ct);
                await composeExecutor.ExecuteUpAsync(
                    fileService.GetInternalWorkspacePath(stack.DockerProjectName), stack.DockerProjectName, target,
                    "up -d (undo environment restore)", ct: ct);
            }
            catch (Exception ex)
            {
                // The safety backup stays; it can be restored by hand.
                logger.LogError(ex, "Could not put {Project} back from {Safety}.", stack.DockerProjectName, safety.Id);
            }
        }
    }

    private sealed record Step(
        BackupSetMember Member,
        BackupManifest Backup,
        string ProjectName,
        Stack? Existing,
        AppRegistry? Registry,
        IReadOnlyDictionary<string, string> Secrets);

    private sealed record Plan(Network Network, IReadOnlyList<Step> Steps);

    /// <summary>Everything that can be checked before anything changes, and what each step will do.</summary>
    private async Task<Plan> PlanAsync(BackupSetManifest set, EnvironmentRestoreRequest request, CancellationToken ct)
    {
        var target = request.TargetNetwork;
        var existingNetwork = await networkRepository.GetByNameAsync(target, ct);
        var network = new Network
        {
            Name = target,
            EnvironmentVariables = MergeVariables(set, existingNetwork, request.SharedSecrets),
            AllowedVersionSuffixes = existingNetwork?.AllowedVersionSuffixes
                ?? set.AllowedVersionSuffixes.Select(s => new AllowedVersionSuffix { Suffix = s }).ToList(),
            CreatedAt = existingNetwork?.CreatedAt ?? DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var steps = new List<Step>();
        foreach (var member in set.Members.OrderBy(m => m.Order))
        {
            var backup = await store.GetAsync(member.ProjectName, member.BackupId, ct)
                ?? throw new RestoreRefusedException($"The backup of '{member.StackName}' in this set is missing.");
            await stackBackups.VerifyAsync(backup, ct);

            var secrets = request.StackSecrets.TryGetValue(member.StackName, out var given)
                ? given
                : new Dictionary<string, string>();
            var projectName = ProjectName.FromStackName(member.StackName, target);
            var existing = await stackRepository.GetAsync(projectName, ct);

            // A stack restored in place keeps its secrets, so only the checks of a new one apply
            // to it for registry, version and values.
            var registry = await restoreAsNew.CheckAgainstAsync(
                backup, member.StackName, network, existing is null ? secrets : WithKeptSecrets(backup, secrets), ct);

            steps.Add(new Step(member, backup, projectName, existing, registry, secrets));
        }

        return new Plan(network, steps);
    }

    /// <summary>The set's variables over the environment's; a secret comes from the request or stays.</summary>
    private List<EnvironmentVariable> MergeVariables(
        BackupSetManifest set, Network? existing, IReadOnlyDictionary<string, string> sharedSecrets)
    {
        var merged = (existing?.EnvironmentVariables ?? []).Select(Copy).ToDictionary(v => v.Name, StringComparer.Ordinal);

        foreach (var variable in set.SharedVariables)
        {
            if (!variable.IsSecret)
            {
                merged[variable.Name] = new EnvironmentVariable { Name = variable.Name, Value = variable.Value ?? "" };
                continue;
            }

            if (sharedSecrets.TryGetValue(variable.Name, out var secret) && !string.IsNullOrEmpty(secret))
                merged[variable.Name] = new EnvironmentVariable { Name = variable.Name, Value = protector.Protect(secret), IsSecret = true };
            else if (!merged.TryGetValue(variable.Name, out var kept) || !kept.IsSecret)
                throw new RestoreRefusedException($"The environment's secret '{variable.Name}' needs a value.");
        }

        return merged.Values.ToList();
    }

    /// <summary>For the check only: a stack restored in place still has the secrets it has.</summary>
    private static Dictionary<string, string> WithKeptSecrets(BackupManifest backup, IReadOnlyDictionary<string, string> given)
    {
        var secrets = new Dictionary<string, string>(given);
        foreach (var name in backup.SecretNames)
            secrets.TryAdd(name, "kept");
        return secrets;
    }

    private async Task<List<Stack>> MembersOfAsync(string networkName, CancellationToken ct)
        => (await stackRepository.ListAsync(ct))
            .Where(s => s.NetworkName == networkName)
            .OrderBy(s => s.CreatedAt)
            .ToList();

    private static EnvironmentVariable Copy(EnvironmentVariable v) => new() { Name = v.Name, Value = v.Value, IsSecret = v.IsSecret };
}
