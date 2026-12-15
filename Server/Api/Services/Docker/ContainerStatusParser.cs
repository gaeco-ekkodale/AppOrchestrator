// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using System.Text.RegularExpressions;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <summary>
/// Turns Docker's <c>State</c> and free-text <c>Status</c> fields into a single container state.
///
/// The container list carries no structured health field — only an inspection does, and that
/// costs one round-trip per container. Since a stack listing would otherwise need dozens of
/// them, the list view parses the status text and the detail view inspects.
/// </summary>
public static partial class ContainerStatusParser
{
    /// <summary>
    /// Derives the container state, folding the healthcheck result into the lifecycle state
    /// the way <c>docker ps</c> presents it.
    /// </summary>
    /// <param name="state">Docker's <c>State</c> field, e.g. <c>running</c>.</param>
    /// <param name="status">Docker's status line, e.g. <c>Up 2 hours (healthy)</c>.</param>
    public static ContainerState Parse(string? state, string? status)
    {
        var lifecycle = ParseLifecycle(state);

        // Health only refines the running state; a stopped container has no meaningful health.
        if (lifecycle != ContainerState.Running)
            return lifecycle;

        return ParseHealth(status) switch
        {
            HealthResult.Unhealthy => ContainerState.Unhealthy,
            HealthResult.Starting => ContainerState.Starting,
            HealthResult.Healthy => ContainerState.Healthy,

            // No healthcheck defined: running is all Docker can tell us.
            _ => ContainerState.Running
        };
    }

    /// <summary>
    /// Extracts the exit code from a status such as <c>Exited (137) 3 minutes ago</c>.
    /// Returns <c>null</c> while the container is still running.
    /// </summary>
    public static int? ParseExitCode(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return null;

        var match = ExitCodePattern().Match(status);
        return match.Success && int.TryParse(match.Groups["code"].Value, out var code) ? code : null;
    }

    /// <summary>Healthcheck result read from a status line, before it is folded into the state.</summary>
    internal enum HealthResult
    {
        None,
        Starting,
        Healthy,
        Unhealthy
    }

    /// <summary>
    /// Reads the healthcheck result out of texts such as <c>Up 2 hours (healthy)</c> or
    /// <c>Up 5 seconds (health: starting)</c>.
    /// </summary>
    internal static HealthResult ParseHealth(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return HealthResult.None;

        var match = HealthPattern().Match(status);
        if (!match.Success)
            return HealthResult.None;

        return match.Groups["health"].Value.ToLowerInvariant() switch
        {
            "healthy" => HealthResult.Healthy,
            "unhealthy" => HealthResult.Unhealthy,
            "starting" => HealthResult.Starting,
            _ => HealthResult.None
        };
    }

    /// <summary>
    /// Maps Docker's <c>State</c> field. Docker documents this as a closed set, so an
    /// unrecognised value means the daemon reported something new.
    /// </summary>
    internal static ContainerState ParseLifecycle(string? state) => state?.ToLowerInvariant() switch
    {
        "created" => ContainerState.Created,
        "restarting" => ContainerState.Restarting,
        "running" => ContainerState.Running,
        "removing" => ContainerState.Removing,
        "paused" => ContainerState.Paused,
        "exited" => ContainerState.Exited,
        "dead" => ContainerState.Dead,
        _ => ContainerState.Unknown
    };

    // "(healthy)", "(unhealthy)" or "(health: starting)"
    [GeneratedRegex(@"\((?:health:\s*)?(?<health>healthy|unhealthy|starting)\)", RegexOptions.IgnoreCase)]
    private static partial Regex HealthPattern();

    // "Exited (137) 3 minutes ago"
    [GeneratedRegex(@"^Exited\s*\((?<code>-?\d+)\)", RegexOptions.IgnoreCase)]
    private static partial Regex ExitCodePattern();
}
