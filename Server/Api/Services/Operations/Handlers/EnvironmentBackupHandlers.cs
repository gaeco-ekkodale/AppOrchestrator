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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;

public record BackupEnvironmentCommand(string NetworkName, BackupReason Reason) : IOperationCommand;

public record RestoreEnvironmentCommand(string SourceNetwork, string SetId, EnvironmentRestoreRequest Request) : IOperationCommand;

public record ExportEnvironmentBackupCommand(string NetworkName, string SetId, string? Password) : IOperationCommand;

/// <summary>Operations on a whole environment hold this key besides every stack they touch.</summary>
public static class EnvironmentOperation
{
    public static string Key(string networkName) => $"environment-{networkName}";
}

public sealed class BackupEnvironmentHandler(IEnvironmentBackups environmentBackups)
    : IOperationHandler<BackupEnvironmentCommand>
{
    public async Task<StackDTO?> HandleAsync(BackupEnvironmentCommand command, IOperationContext context, CancellationToken ct)
    {
        context.Report("Backing up the environment");
        var set = await environmentBackups.CaptureAsync(command.NetworkName, command.Reason, ct);
        context.Log("stdout", $"Environment backup {set.Id}: {set.Members.Count} stacks.");
        return null;
    }
}

public sealed class RestoreEnvironmentHandler(IEnvironmentBackups environmentBackups, BackupStore store)
    : IOperationHandler<RestoreEnvironmentCommand>
{
    public async Task<StackDTO?> HandleAsync(RestoreEnvironmentCommand command, IOperationContext context, CancellationToken ct)
    {
        var set = await store.GetSetAsync(command.SourceNetwork, command.SetId, ct)
            ?? throw new KeyNotFoundException($"Environment backup '{command.SetId}' of '{command.SourceNetwork}' was not found.");

        context.Report("Restoring the environment");
        await environmentBackups.RestoreAsync(set, command.Request, ct);
        context.Log("stdout", $"Restored {set.Members.Count} stacks into {command.Request.TargetNetwork}.");
        return null;
    }
}

public sealed class ExportEnvironmentBackupHandler(BackupTransfer transfer, BackupStore store)
    : IOperationHandler<ExportEnvironmentBackupCommand>
{
    public async Task<StackDTO?> HandleAsync(ExportEnvironmentBackupCommand command, IOperationContext context, CancellationToken ct)
    {
        var set = await store.GetSetAsync(command.NetworkName, command.SetId, ct)
            ?? throw new KeyNotFoundException($"Environment backup '{command.SetId}' of '{command.NetworkName}' was not found.");

        var members = new List<BackupManifest>();
        foreach (var member in set.Members)
            members.Add(await store.GetAsync(member.ProjectName, member.BackupId, ct)
                ?? throw new InvalidDataException($"The backup of '{member.StackName}' in this set is missing."));

        context.Report("Writing export");
        await transfer.ExportAsync(
            EnvironmentBackupExports.OwnerKey(command.NetworkName),
            new BackupExportInfo { Type = "Set", Id = set.Id, ExportedAt = DateTime.UtcNow },
            members,
            new Dictionary<string, string> { [BackupSetManifest.FileName] = JsonSerializer.Serialize(set, BackupStore.Json) },
            command.Password,
            ct);

        context.Log("stdout", "Export ready.");
        return null;
    }
}

public static class EnvironmentBackupExports
{
    public static string OwnerKey(string networkName) => Path.Combine("_environments", BackupStore.EnsureValidNetwork(networkName));
}
