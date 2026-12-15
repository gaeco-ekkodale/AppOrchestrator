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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <inheritdoc cref="IStackDeploymentService"/>
public class StackDeploymentService(
    IStackRepository stackRepo,
    IAppRegistryRepository appRegistryRepo,
    IDockerProjectService dockerProjectService,
    IAppRegistryClient appRegistryClient,
    IFileService fileService,
    IComposeOperationExecutor composeExecutor,
    IStackBackupService backupService,
    IStackValuesService stackValues,
    IStackRenamer renamer,
    ILogger<StackDeploymentService> logger)
    : IStackDeploymentService
{

    /// <inheritdoc/>
    public async Task<Stack> ReserveFromRegistryAsync(CreateStackFromRegistryCommand command, CancellationToken ct = default)
    {
        var registry = await appRegistryRepo.GetByIdAsync(command.RegistryId, ct)
            ?? throw new KeyNotFoundException($"Registry '{command.RegistryId}' was not found.");

        var projectName = ProjectName.FromStackName(command.StackName, command.NetworkName);
        var existing = await stackRepo.GetAsync(projectName, ct);
        if (existing is not null)
            throw new InvalidOperationException($"A stack named '{command.StackName}' already exists.");

        var stack = new RegistryStack
        {
            Id = Guid.NewGuid(),
            StackName = command.StackName,
            DockerProjectName = projectName,
            AppRegistryId = registry.Id,
            PackageId = command.PackageId,
            PackageVersion = command.Version,
            NetworkName = command.NetworkName,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await stackRepo.AddAsync(stack, ct);
        return (await stackRepo.GetAsync(projectName, ct))!;
    }

    /// <inheritdoc/>
    public async Task ProvisionFromRegistryAsync(
        CreateStackFromRegistryCommand command,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
    {
        var registry = await appRegistryRepo.GetByIdAsync(command.RegistryId, ct)
            ?? throw new KeyNotFoundException($"Registry '{command.RegistryId}' was not found.");

        var projectName = ProjectName.FromStackName(command.StackName, command.NetworkName);

        await using var composeStream = await appRegistryClient.FetchComposeFileAsync(
            registry,
            command.PackageId,
            command.Version,
            ct);

        await using var zipStream = await appRegistryClient.DownloadPackageZipAsync(
            registry,
            command.PackageId,
            command.Version,
            ct);

        await DeployAsync(projectName, composeStream, zipStream, command.EnvConfig, command.Version, command.NetworkName, progress, ct);
    }

    /// <inheritdoc/>
    public async Task<Stack> ReserveCustomAsync(CreateCustomStackCommand command, CancellationToken ct = default)
    {
        var projectName = ProjectName.FromStackName(command.StackName, command.NetworkName);
        var existing = await stackRepo.GetAsync(projectName, ct);
        if (existing is not null)
            throw new InvalidOperationException($"A stack named '{command.StackName}' already exists.");

        var stack = new CustomStack
        {
            Id = Guid.NewGuid(),
            StackName = command.StackName,
            DockerProjectName = projectName,
            NetworkName = command.NetworkName,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await stackRepo.AddAsync(stack, ct);
        return (await stackRepo.GetAsync(projectName, ct))!;
    }

    /// <inheritdoc/>
    public async Task ProvisionCustomAsync(
        CreateCustomStackCommand command,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
    {
        var projectName = ProjectName.FromStackName(command.StackName, command.NetworkName);

        // Custom stacks ship no package files.
        await using var composeStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(command.ComposeContent));
        await DeployAsync(projectName, composeStream, packageZip: null, command.EnvConfig, packageVersion: null, command.NetworkName, progress, ct);
    }

    /// <inheritdoc/>
    public async Task RedeployAsync(
        string projectName,
        bool forceRecreate = false,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
    {
        var stack = await stackRepo.GetAsync(projectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{projectName}' was not found.");

        // The workspace is left exactly as it is. Everything a redeploy is for - the
        // environment's shared variables - is injected into the compose process, not written
        // to disk, so there is nothing here to rewrite and no .env to mangle on the way.
        await RunComposeUpOrThrowAsync(
            fileService.GetInternalWorkspacePath(projectName),
            projectName,
            "up -d (redeploy)",
            stack.NetworkName ?? "",
            ct,
            progress,
            forceRecreate);

        logger.LogInformation("Stack {Project} redeployed.", projectName);
    }

    /// <inheritdoc/>
    public async Task<Stack> CloneAsync(CloneStackCommand command, CancellationToken ct = default)
    {
        var source = await stackRepo.GetAsync(command.SourceProjectName, ct)
            ?? throw new KeyNotFoundException($"Source stack '{command.SourceProjectName}' was not found.");

        var cloneStackName = command.StackName ?? source.StackName;
        var cloneNetworkName = command.NetworkName ?? source.NetworkName ?? "";

        // The project name is derived from both name and network, so a clone is only distinguishable
        // when at least one of them changes.
        var newProjectName = ProjectName.FromStackName(cloneStackName, cloneNetworkName);
        if (string.Equals(newProjectName, source.DockerProjectName, StringComparison.Ordinal))
            throw new ArgumentException(
                "A clone needs either a different stack name or a different network.", nameof(command));

        var conflict = await stackRepo.GetAsync(newProjectName, ct);
        if (conflict is not null)
            throw new InvalidOperationException($"A stack named '{cloneStackName}' already exists on network '{cloneNetworkName}'.");

        var newWorkspacePath = fileService.GetInternalWorkspacePath(newProjectName);
        var sourceWorkspacePath = fileService.GetInternalWorkspacePath(source.DockerProjectName);

        if (fileService.DirectoryExists(sourceWorkspacePath))
        {
            // Compose, package files and volume data - the clone starts from identical state.
            // The values follow below as the clone's first revision.
            fileService.CopyDirectory(sourceWorkspacePath, newWorkspacePath, overwrite: true);
            fileService.DeleteLegacyEnvFile(newWorkspacePath);
            logger.LogInformation("Copied workspace from {Source} to {Target}", sourceWorkspacePath, newWorkspacePath);
        }
        else
        {
            logger.LogWarning("Source workspace {Path} not found - creating empty workspace for clone.", sourceWorkspacePath);
            fileService.CreateDirectory(newWorkspacePath);
        }

        Stack clone = source switch
        {
            RegistryStack rs => new RegistryStack
            {
                Id = Guid.NewGuid(),
                StackName = cloneStackName,
                DockerProjectName = newProjectName,
                AppRegistryId = rs.AppRegistryId,
                PackageId = rs.PackageId,
                PackageVersion = rs.PackageVersion,
                NetworkName = cloneNetworkName,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            },
            _ => new CustomStack
            {
                Id = Guid.NewGuid(),
                StackName = cloneStackName,
                DockerProjectName = newProjectName,
                NetworkName = cloneNetworkName,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }
        };

        await stackRepo.AddAsync(clone, ct);
        await stackValues.RecordAsync(
            clone, StackRevisionReason.Cloned, await stackValues.GetCurrentAsync(source, ct), ct: ct);

        return (await stackRepo.GetAsync(newProjectName, ct))!;
    }

    /// <inheritdoc/>
    public async Task<Stack> UpdateAsync(
        UpdateStackCommand command,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
    {
        if (command.StackName is null && command.Version is null && command.EnvConfig is null && command.NetworkName is null)
            throw new ArgumentException("Provide at least one of StackName, Version, EnvConfig or NetworkName.", nameof(command));

        var stack = await stackRepo.GetAsync(command.ProjectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{command.ProjectName}' was not found.");

        // The display name is only a label: changing it leaves the project alone.
        if (command.StackName is not null)
            stack.StackName = command.StackName;

        // Null means "leave it where it is". There is no third case: a stack cannot be moved
        // out of every environment, and FromStackName refuses the attempt.
        var effectiveNetworkName = command.NetworkName ?? stack.NetworkName ?? "";

        // The project name carries the environment, so a move gives the stack a new id; the
        // part that names the stack stays.
        if (command.NetworkName is not null && command.NetworkName != stack.NetworkName)
        {
            var newProjectName = ProjectName.FromStackName(
                ProjectName.SlugOf(stack.DockerProjectName, stack.NetworkName), command.NetworkName);
            await renamer.RenameAsync(stack, newProjectName, ct);
        }

        if (command.Version is not null || command.EnvConfig is not null)
        {
            var values = command.EnvConfig ?? await stackValues.GetCurrentAsync(stack, ct);

            if (command.Version is not null)
            {
                if (stack is not RegistryStack registryStack)
                    throw new ArgumentException("This is a custom stack with no linked registry - version update is not supported.", nameof(command));

                var registry = await appRegistryRepo.GetByIdAsync(registryStack.AppRegistryId, ct)
                    ?? throw new KeyNotFoundException($"Source registry (id={registryStack.AppRegistryId}) was not found.");

                await using var composeStream = await appRegistryClient.FetchComposeFileAsync(
                    registry,
                    registryStack.PackageId,
                    command.Version,
                    ct);

                // Each version ships its own set of mounted package files.
                await using var zipStream = await appRegistryClient.DownloadPackageZipAsync(
                    registry,
                    registryStack.PackageId,
                    command.Version,
                    ct);

                await backupService.ApplyWithBackupAsync(
                    stack, composeStream, values, StackRevisionReason.Updated, command.Version,
                    effectiveNetworkName, zipStream, progress, ct, command.TakenBackup);
                registryStack.PackageVersion = command.Version;
            }
            else
            {
                await UpdateValuesAsync(stack, values, effectiveNetworkName, progress, ct);
            }
        }
        else if (command.NetworkName is not null)
        {
            // Network (and possibly also the project name) changed without a version or value
            // update. Re-run compose so containers are moved to the new network.
            await RunComposeUpOrThrowAsync(
                fileService.GetInternalWorkspacePath(stack.DockerProjectName), stack.DockerProjectName,
                "up -d (network change)", effectiveNetworkName, ct, progress);
        }

        stack.UpdatedAt = DateTime.UtcNow;

        if (command.NetworkName is not null)
            stack.NetworkName = command.NetworkName;

        await stackRepo.UpdateAsync(stack, ct);

        return (await stackRepo.GetAsync(stack.DockerProjectName, ct))!;
    }

    /// <inheritdoc/>
    public async Task<StackComposeData> UpdateComposeAsync(
        UpdateStackComposeCommand command,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
    {
        var stack = await stackRepo.GetAsync(command.ProjectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{command.ProjectName}' was not found.");

        if (stack is RegistryStack)
            throw new ArgumentException("This stack is linked to a registry. Use stack version updates instead of direct compose editing.", nameof(command));

        await using var composeStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(command.ComposeContent));
        await backupService.ApplyWithBackupAsync(
            stack, composeStream, command.EnvConfig, StackRevisionReason.ComposeChanged, packageVersion: null,
            stack.NetworkName ?? "", packageZip: null, progress, ct);

        stack.UpdatedAt = DateTime.UtcNow;
        await stackRepo.UpdateAsync(stack, ct);

        var workspacePath = fileService.GetInternalWorkspacePath(stack.DockerProjectName);
        return new StackComposeData(
            stack.StackName,
            await fileService.ReadComposeFileAsync(workspacePath, ct),
            (await stackValues.GetViewAsync(stack, ct)).Values);
    }

    /// <inheritdoc/>
    public async Task DeleteAsync(string projectName, CancellationToken ct = default)
    {
        await dockerProjectService.RemoveProjectAsync(projectName, ct);
        var workspacePath = fileService.GetInternalWorkspacePath(projectName);
        if (fileService.DirectoryExists(workspacePath))
            fileService.DeleteDirectory(workspacePath);
        await stackRepo.DeleteAsync(projectName, ct);
    }

    // -----------------------------------------------------------------------
    // Private helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Writes workspace files and runs <c>docker compose up -d</c>.
    /// </summary>
    private async Task DeployAsync(
        string projectName,
        Stream composeStream,
        Stream? packageZip,
        Dictionary<string, string> values,
        string? packageVersion,
        string networkName,
        IProgress<ComposeOutputLine>? progress,
        CancellationToken ct)
    {
        var stack = await stackRepo.GetAsync(projectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{projectName}' was not found.");

        var workspacePath = fileService.GetInternalWorkspacePath(projectName);
        fileService.CreateDirectory(workspacePath);
        await fileService.WriteComposeFileAsync(workspacePath, composeStream, ct);
        await fileService.ExtractPackageFilesAsync(workspacePath, packageZip, ct);

        // A failed first deploy keeps its revision: the stack row stays too, and the values are
        // what the user entered and will want to correct rather than type again.
        await stackValues.RecordAsync(stack, StackRevisionReason.Installed, values, packageVersion, ct);

        // Containers under this project name that no deployment of this stack made: compose
        // would hand their anonymous volumes - configuration and data of whatever ran before -
        // to the new containers.
        if ((await dockerProjectService.GetAllProjectStatesAsync(ct)).For(projectName).Containers.Count > 0)
        {
            var warning =
                $"Containers of an earlier deployment with the project name '{projectName}' exist. The stack starts with " +
                "new anonymous volumes (--renew-anon-volumes) instead of taking over theirs; the old volumes are kept " +
                "until they are pruned.";
            logger.LogWarning("{Warning}", warning);
            progress?.Report(new ComposeOutputLine(OperationLogLine.WarningStream, warning));
            await composeExecutor.ExecuteUpAsync(
                workspacePath, projectName, networkName, "up -d", ComposeRecreate.WithNewAnonymousVolumes, progress, ct);
        }
        else
        {
            await RunComposeUpOrThrowAsync(workspacePath, projectName, "up -d", networkName, ct, progress);
        }

        logger.LogInformation("Stack {Project} deployed.", projectName);
    }

    private async Task UpdateValuesAsync(
        Stack stack,
        IReadOnlyDictionary<string, string> values,
        string networkName,
        IProgress<ComposeOutputLine>? progress,
        CancellationToken ct)
    {
        var revision = await stackValues.RecordAsync(stack, StackRevisionReason.ValuesChanged, values, ct: ct);

        try
        {
            await RunComposeUpOrThrowAsync(
                fileService.GetInternalWorkspacePath(stack.DockerProjectName), stack.DockerProjectName,
                "up -d (values update)", networkName, ct, progress);
        }
        catch
        {
            // The change did not take; the previous values stay in effect.
            await stackValues.DiscardAsync(revision, CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Turns "no network" into the value the foreign key accepts.
    ///
    /// Callers express "no network" as an empty string, but the column is a foreign key: an
    /// empty string points at a network that does not exist, and the insert is rejected. Only
    /// null means unassigned.
    /// </summary>

    private Task RunComposeUpOrThrowAsync(
        string workspacePath,
        string projectName,
        string operation,
        string networkName,
        CancellationToken ct,
        IProgress<ComposeOutputLine>? progress = null,
        bool forceRecreate = false)
        => composeExecutor.ExecuteUpAsync(
            workspacePath, projectName, networkName, operation, forceRecreate, progress, ct);
}
