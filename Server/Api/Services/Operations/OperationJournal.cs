// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Threading.Channels;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <summary>
/// Writes operation changes to the database from a single background loop, so the stored
/// order is the order things happened in.
///
/// Registered as a hosted service before the operation worker: hosted services stop in
/// reverse order, so the worker has finished before this drains what is left.
/// </summary>
public sealed class OperationJournal(
    IServiceScopeFactory scopeFactory,
    ILogger<OperationJournal> logger)
    : IOperationJournal, IHostedService
{
    private readonly Channel<OperationRecord> _pending =
        Channel.CreateUnbounded<OperationRecord>(new UnboundedChannelOptions { SingleReader = true });

    private Task? _writer;

    public void Record(OperationDTO operation, IReadOnlyList<OperationLogLine>? log = null)
        => _pending.Writer.TryWrite(OperationRecordMapper.ToRecord(operation, log));

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _writer = Task.Run(WriteAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _pending.Writer.TryComplete();
        if (_writer is not null)
            await _writer.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task WriteAsync()
    {
        await foreach (var record in _pending.Reader.ReadAllAsync())
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IOperationRecordRepository>()
                    .UpsertAsync(record, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // The operation itself is unaffected; only its stored history misses a step.
                logger.LogWarning(ex, "Could not store operation {OperationId} ({State}).", record.Id, record.State);
            }
        }
    }
}
