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
using Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>
/// Starts the scheduled environment backups. A run counts as done once it is started, even
/// if it fails: the next one comes on schedule instead of being retried in a loop.
/// </summary>
public sealed class BackupScheduler(IServiceScopeFactory scopeFactory, ILogger<BackupScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunDueAsync(DateTime.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Checking the backup schedule failed.");
            }
        }
    }

    public async Task RunDueAsync(DateTime utcNow, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var networks = scope.ServiceProvider.GetRequiredService<INetworkRepository>();
        var launcher = scope.ServiceProvider.GetRequiredService<IOperationLauncher>();
        var environmentBackups = scope.ServiceProvider.GetRequiredService<IEnvironmentBackups>();

        foreach (var network in await networks.ListAsync(ct))
        {
            if (!IsDue(network.BackupInterval, network.BackupTimeUtc, network.LastScheduledBackupAt, utcNow))
                continue;

            try
            {
                await launcher.LaunchAsync(
                    OperationKind.BackupEnvironment,
                    EnvironmentOperation.Key(network.Name),
                    null,
                    new BackupEnvironmentCommand(network.Name, BackupReason.Scheduled),
                    ct,
                    await environmentBackups.StacksOfAsync(network.Name, ct));
            }
            catch (InvalidOperationException ex)
            {
                // Something is running on a stack of the environment; the next minute tries again.
                logger.LogInformation("Scheduled backup of {Network} waits: {Reason}", network.Name, ex.Message);
                continue;
            }

            network.LastScheduledBackupAt = utcNow;
            await networks.UpdateAsync(network, ct);
        }
    }

    /// <summary>Whether a run is due: the scheduled time of day has passed since the last run.</summary>
    public static bool IsDue(BackupInterval interval, TimeOnly timeUtc, DateTime? lastRun, DateTime utcNow)
    {
        if (interval == BackupInterval.None) return false;

        var todayRun = utcNow.Date + timeUtc.ToTimeSpan();
        var latestSlot = utcNow >= todayRun ? todayRun : todayRun.AddDays(-1);

        return interval switch
        {
            BackupInterval.Daily => lastRun is null || lastRun < latestSlot,
            BackupInterval.Weekly => lastRun is null || (lastRun < latestSlot && latestSlot - lastRun.Value >= TimeSpan.FromDays(6.5)),
            _ => false
        };
    }
}
