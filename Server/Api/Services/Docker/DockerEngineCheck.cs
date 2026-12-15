// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.Concurrent;
using Docker.DotNet;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <summary>A problem of the orchestrator's host, shown to every operator.</summary>
public sealed record SystemWarning(string Key, string Message);

/// <summary>Problems of the host the orchestrator runs on, e.g. a Docker Engine that is too old.</summary>
public interface ISystemWarnings
{
    /// <summary>Sets the warning under <paramref name="key"/>; <c>null</c> clears it.</summary>
    void Set(string key, string? message);

    IReadOnlyList<SystemWarning> All();
}

/// <inheritdoc cref="ISystemWarnings"/>
public sealed class SystemWarnings : ISystemWarnings
{
    private readonly ConcurrentDictionary<string, string> _warnings = new(StringComparer.Ordinal);

    public void Set(string key, string? message)
    {
        if (message is null)
            _warnings.TryRemove(key, out _);
        else
            _warnings[key] = message;
    }

    public IReadOnlyList<SystemWarning> All()
        => _warnings.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => new SystemWarning(w.Key, w.Value)).ToList();
}

/// <summary>
/// Checks the Docker Engine version once at startup. Below 25 the engine ignores
/// <c>start_interval</c> in healthchecks and checks only every <c>interval</c>, so services
/// that wait for a healthy dependency start minutes late and deployments run into timeouts.
/// </summary>
public sealed class DockerEngineCheck(
    IDockerClient dockerClient,
    ISystemWarnings warnings,
    ILogger<DockerEngineCheck> logger)
    : BackgroundService
{
    public const int MinimumMajorVersion = 25;

    internal const string WarningKey = "docker-engine-version";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(Timeout);
            var version = await dockerClient.System.GetVersionAsync(timeout.Token);
            Evaluate(version.Version, warnings, logger);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not read the Docker Engine version.");
        }
    }

    /// <summary>Sets or clears the warning for the engine version, e.g. <c>24.0.7</c>.</summary>
    public static void Evaluate(string? version, ISystemWarnings warnings, ILogger logger)
    {
        var major = int.TryParse(version?.Split('.')[0], out var parsed) ? parsed : (int?)null;
        if (major is null || major >= MinimumMajorVersion)
        {
            warnings.Set(WarningKey, null);
            return;
        }

        var message =
            $"Docker Engine {version} is older than {MinimumMajorVersion}. It ignores start_interval in healthchecks, " +
            "so dependent services wait for the full interval and deployments can time out. Update Docker on this host.";
        logger.LogWarning("{Message}", message);
        warnings.Set(WarningKey, message);
    }
}
