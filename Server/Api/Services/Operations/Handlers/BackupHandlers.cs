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
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;

public record BackupStackCommand(string ProjectName) : IOperationCommand;

public record RestoreStackBackupCommand(
    string ProjectName,
    string BackupId,
    RestoreMode Mode,
    bool AcceptVersionMismatch) : IOperationCommand;

public record RestoreStackAsNewCommand(
    string SourceProjectName,
    string BackupId,
    string StackName,
    string NetworkName,
    IReadOnlyDictionary<string, string> Secrets) : IOperationCommand;

public record ExportStackBackupCommand(string ProjectName, string BackupId, string? Password) : IOperationCommand;

/// <summary>Takes a manual backup of a stack.</summary>
public sealed class BackupStackHandler(IStackBackupWorkflow workflow)
    : IOperationHandler<BackupStackCommand>
{
    public async Task<StackDTO?> HandleAsync(BackupStackCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Backing up");
        var manifest = await workflow.BackupAsync(command.ProjectName, BackupReason.Manual, ct);
        context.Log("stdout", $"Backup {manifest.Id}: {manifest.Data.Count} data folders.");
        foreach (var mount in manifest.NotBackedUp)
            context.Log("stderr", $"Not backed up (outside volumes/): {mount}");
        return null;
    }
}

/// <summary>Restores a backup into its stack.</summary>
public sealed class RestoreStackBackupHandler(IStackBackupWorkflow workflow, IStackRepository stackRepository)
    : IOperationHandler<RestoreStackBackupCommand>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(RestoreStackBackupCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Restoring");
        if (command.AcceptVersionMismatch)
            context.Log("stderr", "Restoring data of another package version, confirmed by the caller.");

        await workflow.RestoreAsync(command.ProjectName, command.BackupId, command.Mode, command.AcceptVersionMismatch, ct);

        var stack = await stackRepository.GetAsync(command.ProjectName, ct);
        return stack is null ? null : _mapper.FromEntity(stack);
    }
}

/// <summary>Creates a new stack from a backup.</summary>
public sealed class RestoreStackAsNewHandler(IRestoreAsNew restoreAsNew, BackupStore store)
    : IOperationHandler<RestoreStackAsNewCommand>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(RestoreStackAsNewCommand command, IOperationContext context, CancellationToken ct)
    {
        var manifest = await store.GetAsync(command.SourceProjectName, command.BackupId, ct)
            ?? throw new KeyNotFoundException($"Backup '{command.BackupId}' of '{command.SourceProjectName}' was not found.");

        context.Report("Restoring as new stack");
        var stack = await restoreAsNew.RestoreAsync(manifest, command.StackName, command.NetworkName, command.Secrets, ct);
        return _mapper.FromEntity(stack);
    }
}

/// <summary>Writes the export file of a backup, ready for download.</summary>
public sealed class ExportStackBackupHandler(BackupTransfer transfer, BackupStore store)
    : IOperationHandler<ExportStackBackupCommand>
{
    public async Task<StackDTO?> HandleAsync(ExportStackBackupCommand command, IOperationContext context, CancellationToken ct)
    {
        var manifest = await store.GetAsync(command.ProjectName, command.BackupId, ct)
            ?? throw new KeyNotFoundException($"Backup '{command.BackupId}' of '{command.ProjectName}' was not found.");

        context.Report("Writing export");
        await transfer.ExportAsync(
            command.ProjectName,
            new BackupExportInfo { Type = "Stack", Id = manifest.Id, ExportedAt = DateTime.UtcNow },
            [manifest],
            new Dictionary<string, string>(),
            command.Password,
            ct);

        context.Log("stdout", command.Password is null ? "Export ready." : "Export ready, encrypted with the password.");
        return null;
    }
}
