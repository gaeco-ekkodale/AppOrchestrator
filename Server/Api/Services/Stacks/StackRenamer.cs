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
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <summary>
/// Gives a stack a new id - its Docker project name - and takes everything along that hangs
/// on it: the workspace with its data, the backups and the operation history. The containers
/// are removed under the old name; the caller starts them under the new one.
/// </summary>
public interface IStackRenamer
{
    Task RenameAsync(Stack stack, string newProjectName, CancellationToken ct = default);
}

/// <inheritdoc cref="IStackRenamer"/>
public class StackRenamer(
    IStackRepository stackRepository,
    IOperationRecordRepository operationRecords,
    IDockerProjectService docker,
    IFileService fileService,
    BackupStore backupStore,
    ILogger<StackRenamer> logger)
    : IStackRenamer
{
    public async Task RenameAsync(Stack stack, string newProjectName, CancellationToken ct = default)
    {
        var oldProjectName = stack.DockerProjectName;
        if (string.Equals(oldProjectName, newProjectName, StringComparison.Ordinal))
            return;

        if (await stackRepository.GetAsync(newProjectName, ct) is not null)
            throw new InvalidOperationException($"A stack '{newProjectName}' already exists.");

        // Everything under the old project name has to go, running or not - whatever stays
        // behind is orphaned the moment the name changes. Only Unknown means "nothing there".
        if (await docker.GetProjectStatusAsync(oldProjectName, ct) != Shared.DTOs.StackStatus.Unknown)
            await docker.RemoveProjectAsync(oldProjectName, ct);

        var oldWorkspace = fileService.GetInternalWorkspacePath(oldProjectName);
        var newWorkspace = fileService.GetInternalWorkspacePath(newProjectName);
        if (fileService.DirectoryExists(oldWorkspace))
            fileService.MoveDirectory(oldWorkspace, newWorkspace);
        else
            fileService.CreateDirectory(newWorkspace);

        await backupStore.MoveProjectAsync(oldProjectName, newProjectName, ct);
        await operationRecords.RenameProjectAsync(oldProjectName, newProjectName, ct);

        stack.DockerProjectName = newProjectName;
        stack.UpdatedAt = DateTime.UtcNow;
        await stackRepository.UpdateAsync(stack, ct);

        logger.LogInformation("Renamed stack {Old} to {New}.", oldProjectName, newProjectName);
    }
}
