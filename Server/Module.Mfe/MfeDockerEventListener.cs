// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Domain.Repositories;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;

namespace Gaeco.AppOrchestrator.Module.Mfe;

/// <summary>
/// Background service that watches the Docker event stream and keeps plugin hosts
/// informed about the MFE containers running in their network.
///
/// Plugin hosts are discovered dynamically in each network by the container label
/// <c>orchestrator.platform=true</c>.
/// MFE plugin metadata is collected from the known <c>app.mfe.*</c> labels defined in <see cref="MfeLabels"/>.
///
/// On every relevant lifecycle event (container <c>start</c> / <c>die</c>) a full snapshot
/// of all MFE containers in the affected network is pushed to the registered host so it can
/// reconcile its state.
/// The <c>die</c> event is used for stopped containers (not <c>stop</c>) because <c>die</c>
/// fires only after the process has actually exited, giving an accurate running/stopped state.
///
/// On every connection, at startup and after each reconnect:
/// <list type="number">
///   <item>Connect to the event stream, from a moment before the connection.</item>
///   <item>Find all host-labeled containers and call <see cref="IMfeSyncService.SyncNetworkAsync"/>
///   for each host network.</item>
/// </list>
/// A container that changes before step 2 lists the containers is in that snapshot, one that
/// changes afterwards arrives as event. Docker keeps only its last 256 events for a later
/// connection, a stack starting with health checks fills them within seconds: so the full sync
/// follows the connection, instead of the stream replaying the time the listener was not connected.
///
/// When the Docker socket connection drops the listener reconnects with exponential
/// backoff (2 s to 4 s ... capped at 60 s).
/// </summary>
internal sealed class MfeDockerEventListener(
    IDockerClient dockerClient,
    IMfeSyncService mfeSyncService,
    IServiceScopeFactory serviceScopeFactory,
    IOptions<MfeOptions> options,
    ILogger<MfeDockerEventListener> logger)
    : BackgroundService
{
    /// <summary>
    /// Time a sync waits before it reads the container state. A <c>docker compose up</c> emits
    /// one event per container, and every event would otherwise push its own full snapshot.
    /// </summary>
    private readonly TimeSpan _syncDebounce =
        TimeSpan.FromMilliseconds(Math.Max(0, options.Value.SyncDebounceMilliseconds));

    private readonly ConcurrentDictionary<string, NetworkSyncGate> _syncGates =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Margin before the connection the event stream starts from, for a Docker daemon whose
    /// clock is slightly behind this container's.
    /// </summary>
    private static readonly TimeSpan SinceMargin = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(2);
        while (!stoppingToken.IsCancellationRequested)
        {
            var connectedAt = DateTimeOffset.UtcNow;
            try
            {
                logger.LogInformation("MfeEventListener connecting to Docker event stream.");
                var listening = ListenAsync(FormatSince(ToUnixNanos(connectedAt - SinceMargin)), stoppingToken);
                await SyncAllNetworksAsync(stoppingToken);
                await listening;
                logger.LogWarning("Docker event stream ended. Reconnecting in {Delay}s.", delay.TotalSeconds);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Docker event stream error. Reconnecting in {Delay}s.", delay.TotalSeconds);
            }

            delay = (DateTimeOffset.UtcNow - connectedAt).TotalSeconds > 30
                ? TimeSpan.FromSeconds(2)
                : TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));

            await Task.Delay(delay, stoppingToken);
        }

        logger.LogInformation("MfeEventListener stopped.");
    }

    // -----------------------------------------------------------------------
    // Full sync after connecting
    // -----------------------------------------------------------------------

    private async Task SyncAllNetworksAsync(CancellationToken ct)
    {
        try
        {
            var networks = await ListSyncTargetNetworksAsync(ct);
            if (networks.Count == 0)
            {
                logger.LogDebug("No sync target networks found (registered network + host label required). MFE sync skipped.");
                return;
            }

            logger.LogInformation("Syncing {Count} registered host network(s).", networks.Count);
            foreach (var networkName in networks)
                await SyncNetworkCoalescedAsync(networkName, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "MFE sync of all networks failed - continuing.");
        }
    }

    // -----------------------------------------------------------------------
    // Event stream
    // -----------------------------------------------------------------------

    private async Task ListenAsync(string since, CancellationToken ct)
    {
        await dockerClient.System.MonitorEventsAsync(
            new ContainerEventsParameters
            {
                Since = since,
                Filters = new Dictionary<string, IDictionary<string, bool>>
                {
                    ["type"] = new Dictionary<string, bool> { ["container"] = true },
                    // react to all lifecycle events, create/start/stop/die etc. - filtering is done in HandleEvent to avoid missing relevant events
                    // react also to delete/remove events to trigger syncs when containers are removed outside of the orchestrator's control (e.g. via CLI)
                    ["event"] = new Dictionary<string, bool> { ["start"] = true, ["stop"] = true, ["die"] = true, ["destroy"] = true }
                }
            },
            new Progress<Message>(HandleEvent),
            ct);
    }

    private void HandleEvent(Message msg)
    {
        var status = string.IsNullOrEmpty(msg.Action) ? msg.Status : msg.Action;
        var attrs = msg.Actor?.Attributes;
        var containerId = msg.Actor?.ID;

        if (string.IsNullOrEmpty(status) || attrs is null || string.IsNullOrEmpty(containerId))
            return;

        var hasAppLabels = attrs.Keys.Any(MfeLabels.IsAppLabel);
        var looksLikeHost = attrs.TryGetValue(MfeLabels.HostEnabled, out var hostEnabled)
            && string.Equals(hostEnabled, "true", StringComparison.OrdinalIgnoreCase);

        if (!hasAppLabels && !looksLikeHost)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                // Inspect the container directly to find which networks it belongs to.
                // For "destroy" events (docker rm) the container may already be gone — in that
                // case we fall back to syncing all host networks so the host still receives
                // an up-to-date snapshot and can remove the plugin entry.
                ContainerInspectResponse? inspect = null;
                try
                {
                    inspect = await dockerClient.Containers.InspectContainerAsync(containerId, CancellationToken.None);
                }
                catch (DockerContainerNotFoundException)
                {
                    logger.LogDebug(
                        "Event [{Status}]: container [{Id}] is already gone - syncing all registered networks.",
                        status, containerId);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex,
                        "Event [{Status}]: could not inspect container [{Id}] - syncing all registered networks as fallback.",
                        status, containerId);
                }

                IEnumerable<string> matchedNetworks;
                if (inspect is not null)
                {
                    var syncTargetNetworks = await ListSyncTargetNetworksAsync(CancellationToken.None);
                    if (syncTargetNetworks.Count == 0)
                        return;

                    var containerNetworks = inspect.NetworkSettings?.Networks?.Keys
                                           ?? Enumerable.Empty<string>();
                    matchedNetworks = containerNetworks
                        .Where(syncTargetNetworks.Contains)
                        .ToList();

                    if (!matchedNetworks.Any())
                    {
                        logger.LogDebug(
                            "Event [{Status}] for container [{Id}]: no registered network found - MFE event ignored.",
                            status, containerId);
                        return;
                    }
                }
                else
                {
                    // Container is gone: sync every registered network — the sync service
                    // will produce an accurate snapshot without the removed container.
                    matchedNetworks = await ListSyncTargetNetworksAsync(CancellationToken.None);
                }

                foreach (var networkName in matchedNetworks)
                {
                    logger.LogInformation(
                        "MFE container [{Status}] in network [{Network}] - syncing.", status, networkName);
                    await SyncNetworkCoalescedAsync(networkName, CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Error handling Docker event [{Status}] for container [{Id}].", status, containerId);
            }
        });
    }

    /// <summary>The <c>since</c> of the Docker events API: Unix seconds with nine decimals.</summary>
    internal static string FormatSince(long unixNanos) =>
        FormattableString.Invariant($"{unixNanos / 1_000_000_000}.{unixNanos % 1_000_000_000:D9}");

    internal static long ToUnixNanos(DateTimeOffset time) =>
        (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;

    // -----------------------------------------------------------------------
    // Sync scheduling
    // -----------------------------------------------------------------------

    /// <summary>
    /// Pushes a snapshot for the given network, serialized and coalesced per network.
    /// Container events arrive in bursts and are handled on independent threads; without this
    /// gate several full snapshots would be applied to the same plugin host concurrently and
    /// race each other while inserting the same plugins.
    /// </summary>
    private async Task SyncNetworkCoalescedAsync(string networkName, CancellationToken ct)
    {
        var gate = _syncGates.GetOrAdd(networkName, _ => new NetworkSyncGate());

        // At most one sync may wait per network: a queued sync reads the full container state
        // when it runs, so it already covers every event that arrives until then.
        if (Interlocked.Increment(ref gate.Queued) > 1)
        {
            Interlocked.Decrement(ref gate.Queued);
            logger.LogDebug(
                "MFE sync for network [{Network}] is already queued - event coalesced.", networkName);
            return;
        }

        var queueSlotReleased = false;
        try
        {
            await gate.Mutex.WaitAsync(ct);
            try
            {
                await Task.Delay(_syncDebounce, ct);

                // Release the queue slot before syncing: events arriving from here on describe
                // state this run may not see yet and must schedule a follow-up sync.
                Interlocked.Decrement(ref gate.Queued);
                queueSlotReleased = true;

                await mfeSyncService.SyncNetworkAsync(networkName, ct);
            }
            finally
            {
                gate.Mutex.Release();
            }
        }
        finally
        {
            // Never leave the slot taken - the network would stop syncing for good.
            if (!queueSlotReleased)
                Interlocked.Decrement(ref gate.Queued);
        }
    }

    private sealed class NetworkSyncGate
    {
        public readonly SemaphoreSlim Mutex = new(1, 1);
        public int Queued;
    }

    private async Task<HashSet<string>> ListHostNetworksAsync(CancellationToken ct)
    {
        var containers = await dockerClient.Containers.ListContainersAsync(
            new ContainersListParameters
            {
                All = true,
                Filters = new Dictionary<string, IDictionary<string, bool>>
                {
                    ["label"] = new Dictionary<string, bool>
                    {
                        [$"{MfeLabels.HostEnabled}=true"] = true
                    }
                }
            },
            ct);

        return containers
            .SelectMany(c => c.NetworkSettings?.Networks?.Keys ?? Enumerable.Empty<string>())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<HashSet<string>> ListRegisteredNetworksAsync(CancellationToken ct)
    {
        using var scope = serviceScopeFactory.CreateScope();
        var networkRepository = scope.ServiceProvider.GetRequiredService<INetworkRepository>();
        var networks = await networkRepository.ListAsync(ct);

        return networks
            .Select(n => n.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<HashSet<string>> ListSyncTargetNetworksAsync(CancellationToken ct)
    {
        var hostNetworks = await ListHostNetworksAsync(ct);
        if (hostNetworks.Count == 0)
            return [];

        var registeredNetworks = await ListRegisteredNetworksAsync(ct);
        if (registeredNetworks.Count == 0)
            return [];

        hostNetworks.IntersectWith(registeredNetworks);
        return hostNetworks;
    }

}