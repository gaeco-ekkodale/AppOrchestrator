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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>Manual and scheduled backups of a stack, and restoring one in place.</summary>
public interface IStackBackupWorkflow
{
    Task<BackupManifest> BackupAsync(string projectName, BackupReason reason, CancellationToken ct = default);

    /// <summary>
    /// Restores a backup into its stack. A safety backup is taken first; if the restored stack
    /// does not come up, the safety backup is put back.
    /// </summary>
    Task RestoreAsync(string projectName, string backupId, RestoreMode mode, bool acceptVersionMismatch, CancellationToken ct = default);
}

/// <inheritdoc cref="IStackBackupWorkflow"/>
public class StackBackupWorkflow(
    IStackRepository stackRepository,
    IStackBackups stackBackups,
    BackupStore store,
    IFileService fileService,
    IComposeOperationExecutor composeExecutor,
    IDockerProjectService docker,
    ILogger<StackBackupWorkflow> logger)
    : IStackBackupWorkflow
{
    private static readonly TimeSpan RollbackTimeout = TimeSpan.FromMinutes(15);

    public async Task<BackupManifest> BackupAsync(string projectName, BackupReason reason, CancellationToken ct = default)
    {
        var stack = await stackRepository.GetAsync(projectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{projectName}' was not found.");

        var manifest = await stackBackups.CaptureAsync(stack, reason, StopMode.StopAndRestart, ct: ct);
        await store.ApplyRetentionAsync(projectName, store.AllSetIds(), CancellationToken.None);
        return manifest;
    }

    public async Task RestoreAsync(
        string projectName, string backupId, RestoreMode mode, bool acceptVersionMismatch, CancellationToken ct = default)
    {
        var stack = await stackRepository.GetAsync(projectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{projectName}' was not found.");
        var manifest = await store.GetAsync(projectName, backupId, ct)
            ?? throw new KeyNotFoundException($"Backup '{backupId}' of stack '{projectName}' was not found.");

        await stackBackups.VerifyAsync(manifest, ct);
        EnsureVersionAccepted(stack, manifest, mode, acceptVersionMismatch);

        var safety = await stackBackups.CaptureAsync(stack, BackupReason.BeforeRestore, StopMode.StopAndLeaveStopped, ct: ct);

        try
        {
            await stackBackups.RestoreInPlaceAsync(stack, manifest, mode, ct: ct);
            await UpAsync(stack, "up -d (restore)", ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Restoring {Backup} into {Project} failed - putting back {Safety}.", backupId, projectName, safety.Id);

            try
            {
                using var rollback = new CancellationTokenSource(RollbackTimeout);
                await docker.StopProjectAsync(projectName, rollback.Token);
                await stackBackups.RestoreInPlaceAsync(stack, safety, RestoreMode.Full, ct: rollback.Token);
                await UpAsync(stack, "up -d (restore safety backup)", rollback.Token);
            }
            catch (Exception rollbackEx)
            {
                logger.LogError(rollbackEx, "Putting back {Safety} into {Project} also failed.", safety.Id, projectName);
            }

            throw;
        }

        await store.ApplyRetentionAsync(projectName, store.AllSetIds(), CancellationToken.None);
    }

    /// <summary>
    /// Data from another package version is allowed, but only on purpose: the application may
    /// not read it. The full mode brings the matching version along and needs no confirmation.
    /// </summary>
    public static void EnsureVersionAccepted(Stack stack, BackupManifest manifest, RestoreMode mode, bool accepted)
    {
        if (mode != RestoreMode.DataOnly) return;

        var current = (stack as RegistryStack)?.PackageVersion;
        if (current == manifest.PackageVersion || accepted) return;

        throw new InvalidOperationException(
            $"The backup holds data of version {manifest.PackageVersion ?? "unknown"}, the stack runs {current ?? "unknown"}. " +
            "Restoring it is at your own risk; confirm with acceptVersionMismatch, or restore in full mode.");
    }

    private Task UpAsync(Stack stack, string operation, CancellationToken ct)
        => composeExecutor.ExecuteUpAsync(
            fileService.GetInternalWorkspacePath(stack.DockerProjectName),
            stack.DockerProjectName,
            stack.NetworkName ?? "",
            operation,
            ct: ct);
}
