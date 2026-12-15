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
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <inheritdoc cref="IStackBackupService"/>
public class StackBackupService(
    IFileService fileService,
    IComposeOperationExecutor composeExecutor,
    IStackValuesService stackValues,
    IStackBackups stackBackups,
    IDockerProjectService docker,
    BackupStore store,
    ILogger<StackBackupService> logger)
    : IStackBackupService
{
    /// <summary>Time budget for a rollback, independent of the caller's cancellation token.</summary>
    private static readonly TimeSpan RestoreTimeout = TimeSpan.FromMinutes(15);

    /// <inheritdoc/>
    public async Task ApplyWithBackupAsync(
        Stack stack,
        Stream newComposeStream,
        IReadOnlyDictionary<string, string> values,
        StackRevisionReason reason,
        string? packageVersion,
        string networkName,
        Stream? packageZip = null,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default,
        BackupManifest? takenBackup = null)
    {
        var projectName = stack.DockerProjectName;
        var workspacePath = fileService.GetInternalWorkspacePath(projectName);

        // Workspace and data as they are now. The stack stays stopped: the update starts it
        // again with the new version.
        var backup = takenBackup
            ?? await stackBackups.CaptureAsync(stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, ct: ct);

        StackRevision? revision = null;
        try
        {
            fileService.CreateDirectory(workspacePath);
            await WriteComposeWithWarningsAsync(workspacePath, newComposeStream, progress, ct);
            await fileService.ExtractPackageFilesAsync(workspacePath, packageZip, ct);

            // Recorded before the compose run: the run takes its values from the newest revision.
            revision = await stackValues.RecordAsync(stack, reason, values, packageVersion, ct);

            await composeExecutor.ExecuteUpAsync(
                workspacePath, projectName, networkName, "up -d (update)", progress: progress, ct: ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Update of {Project} failed - restoring backup {Backup}.", projectName, backup.Id);

            try
            {
                using var restoreCts = new CancellationTokenSource(RestoreTimeout);

                // The values go back first, so the restored workspace runs with the old ones.
                if (revision is not null)
                    await stackValues.DiscardAsync(revision, CancellationToken.None);

                // The new version may already have changed the data, so data goes back too.
                await docker.StopProjectAsync(projectName, restoreCts.Token);
                await stackBackups.RestoreInPlaceAsync(stack, backup, RestoreMode.Full, ct: restoreCts.Token);
                await composeExecutor.ExecuteUpAsync(
                    workspacePath, projectName, networkName, "up -d (restore before-update backup)",
                    progress: progress, ct: restoreCts.Token);
            }
            catch (Exception restoreEx)
            {
                // The caller needs to know why the UPDATE failed. A restore failure on top of
                // that is secondary - log it, but let the original error surface. The backup
                // stays for a manual restore.
                logger.LogError(restoreEx, "Restoring backup {Backup} of {Project} also failed.", backup.Id, projectName);
            }

            throw;
        }

        await store.ApplyRetentionAsync(projectName, store.AllSetIds(), CancellationToken.None);
    }

    /// <summary>
    /// Writes the new compose file, and first warns about image changes the data of the stack
    /// may not survive, e.g. a database image with a new major version.
    /// </summary>
    private async Task WriteComposeWithWarningsAsync(
        string workspacePath, Stream newComposeStream, IProgress<ComposeOutputLine>? progress, CancellationToken ct)
    {
        string? previous;
        try
        {
            previous = await fileService.ReadComposeFileAsync(workspacePath, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            previous = null;
        }

        using var reader = new StreamReader(newComposeStream, leaveOpen: true);
        var next = await reader.ReadToEndAsync(ct);

        foreach (var warning in ComposeImageChanges.MajorVersionChangesWithData(previous, next))
        {
            logger.LogWarning("{Warning}", warning);
            progress?.Report(new ComposeOutputLine(OperationLogLine.WarningStream, warning));
        }

        await using var content = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(next));
        await fileService.WriteComposeFileAsync(workspacePath, content, ct);
    }
}
