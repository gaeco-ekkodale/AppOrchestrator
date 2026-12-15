// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gaeco.AppOrchestrator.Module.Mfe;

/// <summary>
/// Tells the plugin host about a stack that has just been deployed or removed.
///
/// A failed sync never fails the deployment: the stack runs. The environment keeps a notice
/// and the sync is retried (<see cref="MfeSyncRetryService"/>); with
/// <see cref="MfeOptions.BlockDeploymentOnSyncFailure"/> the operation also carries a warning.
/// </summary>
internal sealed class MfeStackLifecycleHook(
    IMfeSyncService syncService,
    IOptions<MfeOptions> options,
    ILogger<MfeStackLifecycleHook> logger)
    : IStackLifecycleHook
{
    public string Name => "mfe";

    public async Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(context.NetworkName))
            return;

        context.Reporter.Report("Syncing plugin host");

        try
        {
            await syncService.SyncAfterDeployAsync(context.NetworkName, context.DockerProjectName, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Report(context, ex, $"deploy of {context.DockerProjectName}");

            if (options.Value.BlockDeploymentOnSyncFailure)
                context.Reporter.Warn(
                    "The stack is deployed, but the plugin host in its network could not be synced yet: " +
                    $"{ex.Message} The sync is retried. Check that a host container with orchestrator.platform=true " +
                    "runs in the network and carries its key in orchestrator.platform.key.");
        }
    }

    /// <summary>
    /// A removal is only ever reported, never blocking: the stack is already gone, so there is
    /// no operation left to fail. The event listener sees the same removal, but not reliably -
    /// a container that is destroyed before its event is handled leaves nothing to inspect.
    /// Doing it here makes the deletion deterministic.
    /// </summary>
    public async Task OnAfterDeleteAsync(StackLifecycleContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(context.NetworkName))
            return;

        context.Reporter.Report("Syncing plugin host");

        try
        {
            await syncService.SyncNetworkAsync(context.NetworkName, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Report(context, ex, $"removal of {context.DockerProjectName}");
        }
    }

    private void Report(StackLifecycleContext context, Exception ex, string what)
    {
        logger.LogWarning(ex, "Plugin host sync after {What} failed.", what);
        context.Reporter.Log("stderr", $"Plugin host sync failed: {ex.Message}");
    }
}
