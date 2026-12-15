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
using Docker.DotNet;
using Docker.DotNet.Models;
using System.Collections.Concurrent;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <summary>
/// Watches Docker for container changes and tells connected clients which stack they affect.
///
/// Operations cover what the orchestrator itself does. This covers everything else: a
/// healthcheck turning green after its start period, a container exiting on its own, a restart
/// loop, or someone typing <c>docker stop</c> — none of which any operation reports. Without
/// this the UI could only find out by asking again on a timer, which is why it used to sit on
/// "Starting" until something happened to refetch.
///
/// The event carries the project name and nothing else. Reading the state here would race the
/// next event anyway; the client refetches, and what it gets back is current by definition.
///
/// A second connection to <c>MonitorEvents</c>, deliberately: the MFE listener filters on
/// plugin labels very early, and widening that filter would put this squarely in the path of
/// the plugin-host sync. Two subscribers cost the daemon very little.
/// </summary>
public sealed class StackStateEventListener(
    IDockerClient dockerClient,
    IOperationEventBus eventBus,
    ILogger<StackStateEventListener> logger)
    : BackgroundService
{
    /// <summary>The label Compose puts on every container it creates.</summary>
    private const string ComposeProjectLabel = "com.docker.compose.project";

    /// <summary>
    /// How long changes are collected before the clients are told.
    ///
    /// A <c>compose up</c> emits events for every container in the stack, and each one would
    /// otherwise become its own refetch of the whole list.
    /// </summary>
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);

    /// <summary>Projects changed since the last flush. A set, so a burst collapses into one.</summary>
    private readonly ConcurrentDictionary<string, byte> _changed = new(StringComparer.Ordinal);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken) =>
        await Task.WhenAll(ListenWithRetryAsync(stoppingToken), FlushLoopAsync(stoppingToken));

    private async Task ListenWithRetryAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(2);

        while (!ct.IsCancellationRequested)
        {
            var connectedAt = DateTimeOffset.UtcNow;

            try
            {
                logger.LogInformation("StackStateEventListener connecting to Docker event stream.");
                await ListenAsync(ct);
                logger.LogWarning("Docker event stream ended. Reconnecting in {Delay}s.", delay.TotalSeconds);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Docker event stream error. Reconnecting in {Delay}s.", delay.TotalSeconds);
            }

            // A connection that held for a while was healthy, so start over from the short
            // delay rather than punishing it for the disconnect that ended it.
            delay = (DateTimeOffset.UtcNow - connectedAt).TotalSeconds > 30
                ? TimeSpan.FromSeconds(2)
                : TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));

            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        logger.LogInformation("StackStateEventListener stopped.");
    }

    private Task ListenAsync(CancellationToken ct) =>
        dockerClient.System.MonitorEventsAsync(
            new ContainerEventsParameters
            {
                Filters = new Dictionary<string, IDictionary<string, bool>>
                {
                    ["type"] = new Dictionary<string, bool> { ["container"] = true },
                    ["event"] = new Dictionary<string, bool>
                    {
                        ["create"] = true,
                        ["start"] = true,
                        ["stop"] = true,
                        // "die" fires once the process has actually exited, so the state read
                        // after it is the settled one; "stop" alone would report too early.
                        ["die"] = true,
                        ["destroy"] = true,
                        // The whole reason this listener exists: nothing else announces a
                        // healthcheck leaving its start period.
                        ["health_status"] = true
                    }
                }
            },
            new Progress<Message>(HandleEvent),
            ct);

    private void HandleEvent(Message message)
    {
        // Compose writes its project onto every container it creates, and Docker repeats the
        // container's labels on the event - so the stack is known without an inspect call.
        if (message.Actor?.Attributes is not { } attributes)
            return;

        if (!attributes.TryGetValue(ComposeProjectLabel, out var projectName) ||
            string.IsNullOrWhiteSpace(projectName))
            return;

        _changed[projectName] = 0;
    }

    /// <summary>
    /// Publishes what changed, at most once per debounce window per stack.
    /// </summary>
    private async Task FlushLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Debounce);

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                foreach (var projectName in _changed.Keys)
                {
                    if (!_changed.TryRemove(projectName, out _))
                        continue;

                    eventBus.PublishStackState(projectName);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
