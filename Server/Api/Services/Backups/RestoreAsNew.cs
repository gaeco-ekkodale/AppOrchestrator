// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>A restore that cannot go ahead, with the status a caller should get.</summary>
public sealed class RestoreRefusedException(string message, int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>
/// Restores a backup as a new stack: under another name, in another environment, or on
/// another instance after an import. The secrets are not in the backup and are given anew.
/// </summary>
public interface IRestoreAsNew
{
    /// <summary>Everything that can be checked before anything changes.</summary>
    /// <exception cref="RestoreRefusedException">The restore cannot go ahead.</exception>
    Task CheckAsync(BackupManifest manifest, string stackName, string networkName,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default);

    /// <summary>Creates the stack from the backup and starts it. On failure nothing of it remains.</summary>
    Task<Stack> RestoreAsync(BackupManifest manifest, string stackName, string networkName,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default);

    /// <summary>
    /// The checks against an environment as it will be, which may not exist yet; the name
    /// check is left to the caller.
    /// </summary>
    /// <returns>The registry the stack will be linked to, <c>null</c> for a custom stack.</returns>
    Task<AppRegistry?> CheckAgainstAsync(BackupManifest manifest, string stackName, Network network,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default);

    /// <summary>Creates the stack row and puts the backup into its workspace, without starting it.</summary>
    Task<Stack> CreateFromBackupAsync(BackupManifest manifest, string stackName, string networkName, AppRegistry? registry,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default);

    /// <summary>Removes everything a failed restore created.</summary>
    Task RemoveAsync(string projectName);
}

/// <inheritdoc cref="IRestoreAsNew"/>
public class RestoreAsNew(
    BackupStore store,
    IStackBackups stackBackups,
    IStackRepository stackRepository,
    INetworkRepository networkRepository,
    IAppRegistryRepository registryRepository,
    IFileService fileService,
    IComposeOperationExecutor composeExecutor,
    IDockerProjectService docker,
    ILogger<RestoreAsNew> logger)
    : IRestoreAsNew
{
    public async Task CheckAsync(BackupManifest manifest, string stackName, string networkName,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default)
        => await PrepareAsync(manifest, stackName, networkName, secrets, ct);

    public async Task<Stack> RestoreAsync(BackupManifest manifest, string stackName, string networkName,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default)
    {
        var registry = await PrepareAsync(manifest, stackName, networkName, secrets, ct);
        var projectName = ProjectName.FromStackName(stackName, networkName);

        try
        {
            await CreateFromBackupAsync(manifest, stackName, networkName, registry, secrets, ct);
            await composeExecutor.ExecuteUpAsync(
                fileService.GetInternalWorkspacePath(projectName), projectName, networkName,
                "up -d (restore as new stack)", ct: ct);
            return (await stackRepository.GetAsync(projectName, ct))!;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Restoring backup {Backup} as {Project} failed - removing the new stack.", manifest.Id, projectName);
            await RemoveAsync(projectName);
            throw;
        }
    }

    public async Task<Stack> CreateFromBackupAsync(BackupManifest manifest, string stackName, string networkName,
        AppRegistry? registry, IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default)
    {
        await stackBackups.VerifyAsync(manifest, ct);

        var projectName = ProjectName.FromStackName(stackName, networkName);
        Stack stack = registry is not null
            ? new RegistryStack
            {
                StackName = stackName,
                DockerProjectName = projectName,
                NetworkName = networkName,
                AppRegistryId = registry.Id,
                PackageId = manifest.PackageId!,
                PackageVersion = manifest.PackageVersion!
            }
            : new CustomStack { StackName = stackName, DockerProjectName = projectName, NetworkName = networkName };

        await stackRepository.AddAsync(stack, ct);
        stack = (await stackRepository.GetAsync(projectName, ct))!;

        await stackBackups.RestoreInPlaceAsync(stack, manifest, RestoreMode.Full, secrets, ct);
        return stack;
    }

    /// <summary>Removes everything a failed restore created. Also used to undo an environment restore.</summary>
    public async Task RemoveAsync(string projectName)
    {
        try
        {
            await docker.RemoveProjectAsync(projectName, CancellationToken.None);
            var workspace = fileService.GetInternalWorkspacePath(projectName);
            if (fileService.DirectoryExists(workspace))
                fileService.DeleteDirectory(workspace);
            await stackRepository.DeleteAsync(projectName, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Removing {Project} after a failed restore also failed.", projectName);
        }
    }

    private async Task<AppRegistry?> PrepareAsync(BackupManifest manifest, string stackName, string networkName,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct)
    {
        var network = await networkRepository.GetByNameAsync(networkName, ct)
            ?? throw new RestoreRefusedException($"Environment '{networkName}' does not exist.");

        var projectName = ProjectName.FromStackName(stackName, networkName);
        if (await stackRepository.GetAsync(projectName, ct) is not null)
            throw new RestoreRefusedException($"A stack named '{stackName}' already exists in '{networkName}'.", 409);

        return await CheckAgainstAsync(manifest, stackName, network, secrets, ct);
    }

    public async Task<AppRegistry?> CheckAgainstAsync(BackupManifest manifest, string stackName, Network network,
        IReadOnlyDictionary<string, string> secrets, CancellationToken ct = default)
    {
        var networkName = network.Name;
        AppRegistry? registry = null;
        if (manifest.Kind == "Registry")
        {
            registry = (await registryRepository.ListAsync(ct)).FirstOrDefault(r => SameUrl(r.BaseUrl, manifest.RegistryUrl))
                ?? throw new RestoreRefusedException(
                    $"The backup comes from registry '{manifest.RegistryUrl}', which is not registered here. Add it first.");

        }

        var backupDirectory = store.BackupDirectory(manifest.ProjectName, manifest.Id);

        if (manifest.PackageVersion is { } version)
        {
            var composePath = Path.Combine(backupDirectory, BackupStore.WorkspaceFolder, "docker-compose.yml");
            var compose = File.Exists(composePath) ? await File.ReadAllTextAsync(composePath, ct) : null;
            if (VersionRules.Violation(network, version, isPreRelease: null, compose, currentVersion: null) is { } violation)
                throw new RestoreRefusedException(violation);
        }
        var schemaPath = Path.Combine(backupDirectory, BackupStore.WorkspaceFolder, ".env.schema.yaml");
        var schema = EnvSchema.Parse(File.Exists(schemaPath) ? await File.ReadAllTextAsync(schemaPath, ct) : null);
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(
            await File.ReadAllTextAsync(Path.Combine(backupDirectory, BackupStore.ValuesFile), ct), BackupStore.Json) ?? [];

        var restored = new Dictionary<string, string>(values);
        foreach (var (name, secret) in secrets) restored[name] = secret;

        var problems = new ValuesCheckResult(
            ValuesCompletenessCheck.Missing(
                schema,
                restored.Where(v => !string.IsNullOrEmpty(v.Value)).Select(v => v.Key),
                network.EnvironmentVariables.Where(v => v.IsSecret || !string.IsNullOrEmpty(v.Value)).Select(v => v.Name)),
            ValuesCompletenessCheck.Invalid(schema, restored, stored: restored));

        if (problems.HasProblems)
            throw new RestoreRefusedException(MissingValues.Describe(stackName, problems));

        return registry;
    }

    private static bool SameUrl(string a, string? b)
        => b is not null && string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
