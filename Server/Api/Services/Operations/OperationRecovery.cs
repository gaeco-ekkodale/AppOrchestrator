// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Options;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <summary>
/// Picks up what a previous server process left unfinished, before any new operation runs.
///
/// An operation that was queued or running when the server stopped is marked
/// <see cref="OperationState.Interrupted"/>, and its stack stays locked until an operator has
/// looked at it and released it. Nothing is retried or rolled back automatically: the stack
/// may be half updated, and only a person can tell whether to finish, undo or accept that.
/// </summary>
public sealed class OperationRecovery(
    IServiceScopeFactory scopeFactory,
    IOperationRegistry registry,
    Backups.BackupStore backupStore,
    IOptions<OrchestratorOptions> options,
    ILogger<OperationRecovery> logger)
    : IHostedService
{
    public const string InterruptedMessage =
        "The orchestrator stopped before this operation finished. Check the stack, then release it.";

    private static readonly string[] Unfinished =
    [
        nameof(OperationState.Queued),
        nameof(OperationState.Running),
        nameof(OperationState.Interrupted)
    ];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // A backup that was being written when the server stopped is incomplete.
        backupStore.CleanUpUnfinished();

        await using var scope = scopeFactory.CreateAsyncScope();
        var records = scope.ServiceProvider.GetRequiredService<IOperationRecordRepository>();

        foreach (var record in await records.ListUnreleasedAsync(Unfinished, cancellationToken))
        {
            if (record.State != nameof(OperationState.Interrupted))
            {
                record.State = nameof(OperationState.Interrupted);
                record.FinishedAt ??= DateTime.UtcNow;
                record.Error ??= InterruptedMessage;
                await records.UpsertAsync(record, cancellationToken);
            }

            var operation = OperationRecordMapper.ToDto(record, registry.ServerInstanceId);
            if (operation is null)
            {
                logger.LogWarning("Skipped interrupted operation {OperationId}: unknown kind {Kind}.", record.Id, record.Kind);
                continue;
            }

            registry.RestoreInterrupted(operation, OperationRecordMapper.ReadLog(record));
            logger.LogWarning(
                "Operation {OperationId} ({Kind}) on {Project} was interrupted; the stack stays locked until released.",
                record.Id, record.Kind, record.ProjectName);
        }

        var removed = await records.DeleteFinishedBeforeAsync(
            DateTime.UtcNow - options.Value.OperationHistoryRetention,
            nameof(OperationState.Interrupted),
            cancellationToken);

        if (removed > 0)
            logger.LogInformation("Removed {Count} operations past their retention from the history.", removed);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
