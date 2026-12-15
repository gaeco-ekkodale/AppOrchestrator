// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Environments;
using Gaeco.AppOrchestrator.Module.Platform;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaeco.AppOrchestrator.Module.Mfe;

/// <inheritdoc cref="IMfeSyncService"/>
internal sealed class MfeSyncService(
    IDockerClient dockerClient,
    IHttpClientFactory httpClientFactory,
    IEnvironmentNotices notices,
    IOptions<MfeOptions> options,
    ILogger<MfeSyncService> logger)
    : IMfeSyncService
{
    /// <summary>The notice of an environment whose host still waits for a snapshot.</summary>
    internal const string NoticeSource = "mfe-sync";

    private const string ComposeProjectLabel = "com.docker.compose.project";
    private const string ComposeServiceLabel = "com.docker.compose.service";

    private readonly MfeOptions _options = options.Value;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    // -----------------------------------------------------------------------
    // Public API
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public async Task SyncNetworkAsync(
        string networkName,
        CancellationToken ct = default)
    {
        try
        {
            await SyncCoreAsync(networkName, deployedProjectName: null, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down; the notice stays as it was.
        }
        catch (Exception ex)
        {
            notices.Set(networkName, NoticeSource, ex.Message);
            logger.LogWarning(ex, "MFE sync for network [{Network}] failed.", networkName);
        }
    }

    /// <inheritdoc/>
    public async Task SyncAfterDeployAsync(
        string networkName,
        string dockerProjectName,
        CancellationToken ct = default)
    {
        try
        {
            await SyncCoreAsync(networkName, dockerProjectName, ct);
        }
        catch (HttpRequestException ex)
        {
            notices.Set(networkName, NoticeSource, ex.Message);
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            notices.Set(networkName, NoticeSource, ex.Message);
            logger.LogWarning(ex, "MFE sync for network [{Network}] failed.", networkName);
        }
    }

    /// <inheritdoc/>
    public async Task RetryPendingAsync(CancellationToken ct = default)
    {
        foreach (var network in notices.EnvironmentsWith(NoticeSource))
            await SyncNetworkAsync(network, ct);
    }

    // -----------------------------------------------------------------------
    // Core
    // -----------------------------------------------------------------------

    private async Task SyncCoreAsync(
        string networkName,
        string? deployedProjectName,
        CancellationToken ct)
    {
        var allContainers = await dockerClient.Containers.ListContainersAsync(
            new ContainersListParameters { All = true }, ct);

        var (host, hostError) = PlatformHost.Resolve(allContainers, networkName);

        var strict = deployedProjectName is not null
            && allContainers
                .Where(c => BelongsToProject(c, deployedProjectName))
                .Any(IsPluginContainer);

        if (host is null)
        {
            if (strict)
                throw new HttpRequestException(
                    $"Plugin host could not be resolved for network '{networkName}': {hostError}");

            logger.LogWarning("MFE sync skipped for network [{Network}] - {Reason}", networkName, hostError);
            return;
        }

        // A host without its key is a host set up wrong, not one that is absent: always a notice.
        if (host.Key is null)
        {
            var missing = PlatformHost.MissingKey(networkName);
            notices.Set(networkName, NoticeSource, missing);
            if (strict)
                throw new HttpRequestException(missing);

            logger.LogWarning("MFE sync skipped for network [{Network}] - {Reason}", networkName, missing);
            return;
        }

        var plugins = new List<MfePayload>();
        var appContainers = new List<MfeContainerPayload>();

        foreach (var container in allContainers
                     .Where(c => c.NetworkSettings?.Networks?.ContainsKey(networkName) == true)
                     .Where(c => c.Labels is not null && !PlatformHost.IsHost(c.Labels)))
        {
            var labels = container.Labels
                .Where(l => MfeLabels.IsAppLabel(l.Key))
                .ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal);
            if (labels.Count == 0 && !IsPluginContainer(container))
                continue;

            appContainers.Add(new MfeContainerPayload
            {
                Service = GetLabel(container.Labels, ComposeServiceLabel) ?? ContainerName(container),
                Project = GetLabel(container.Labels, ComposeProjectLabel),
                Labels = labels
            });
            if (IsPluginContainer(container))
                plugins.Add(BuildPlugin(container));
        }

        logger.LogInformation(
            "MFE sync for network [{Network}]: {Count} MFE container(s), {Apps} container(s) with app labels found.",
            networkName, plugins.Count, appContainers.Count);

        await PutSnapshotAsync(networkName, host, new MfeSnapshot(plugins, appContainers, host.Project), strict, ct);
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    /// <summary>A container is an MFE when it names its module federation entry point.</summary>
    private static bool IsPluginContainer(ContainerListResponse container) =>
        GetLabel(container.Labels, MfeLabels.EntrypointPath) is not null;

    private static string ContainerName(ContainerListResponse container) =>
        container.Names?.FirstOrDefault()?.TrimStart('/') ?? container.ID;

    private static bool BelongsToProject(ContainerListResponse container, string projectName) =>
        container.Labels.TryGetValue(ComposeProjectLabel, out var value)
        && string.Equals(value, projectName, StringComparison.OrdinalIgnoreCase);

    private static MfePayload BuildPlugin(ContainerListResponse container)
    {
        return new MfePayload
        {
            Client = container.Labels.TryGetValue(MfeLabels.Client, out var client) ? client : null,
            DisplayName = GetLabel(container.Labels, MfeLabels.DisplayName),
            Description = GetLabel(container.Labels, MfeLabels.Description),
            ContainerBaseUrl = PlatformHost.InternalUrl(container),
            IconPath = GetLabel(container.Labels, MfeLabels.IconPath),
            EntrypointPath = GetLabel(container.Labels, MfeLabels.EntrypointPath) ?? string.Empty,
            ExposedModule = GetLabel(container.Labels, MfeLabels.ExposedModule) ?? string.Empty,
            Route = GetLabel(container.Labels, MfeLabels.Route) ?? string.Empty,
            State = string.Equals(container.State, "running", StringComparison.OrdinalIgnoreCase)
                ? MfePluginState.Running
                : MfePluginState.Stopped
        };
    }

    private static string? GetLabel(IDictionary<string, string> labels, string key)
    {
        return labels.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;
    }

    private async Task PutSnapshotAsync(
        string networkName,
        PlatformHostEndpoint host,
        MfeSnapshot payload,
        bool strict,
        CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(MfeModuleExtensions.MfeHttpClientName);
        var targetUrl = host.Url.TrimEnd('/') + _options.HostSyncPath;
        var maxRetries = Math.Max(1, _options.MaxRetries);
        var retryDelay = TimeSpan.FromSeconds(Math.Max(0, _options.RetryDelaySeconds));
        Exception? lastError = null;

        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Put, targetUrl)
                {
                    Content = JsonContent.Create(payload, options: JsonOpts)
                };
                request.Headers.Add(PlatformHost.KeyHeader, host.Key);

                var response = await client.SendAsync(request, ct);

                if (response.IsSuccessStatusCode)
                {
                    notices.Set(networkName, NoticeSource, null);
                    logger.LogInformation(
                        "MFE sync for network [{Network}] succeeded ({Count} plugin(s), {Apps} container(s) with app labels).",
                        networkName, payload.Plugins.Count, payload.Containers.Count);
                    return;
                }

                var body = await response.Content.ReadAsStringAsync(ct);
                var message = response.StatusCode == HttpStatusCode.Unauthorized
                    ? PlatformHost.RefusedKey(networkName)
                    : string.IsNullOrWhiteSpace(body)
                    ? $"MFE sync for network [{networkName}] returned {(int)response.StatusCode} from {targetUrl}."
                    : PlatformHostMessages.From(body);
                lastError = new HttpRequestException(message, null, response.StatusCode);

                if (attempt < maxRetries && response.StatusCode >= HttpStatusCode.InternalServerError)
                {
                    logger.LogWarning(
                        "MFE sync attempt {Attempt}/{Max} for [{Network}] returned {StatusCode}, retrying in {Delay}s…",
                        attempt, maxRetries, networkName, (int)response.StatusCode, retryDelay.TotalSeconds);
                    await Task.Delay(retryDelay, ct);
                    continue;
                }

                break;
            }
            catch (HttpRequestException ex)
            {
                lastError = ex;
                if (attempt < maxRetries)
                {
                    logger.LogWarning(
                        "MFE sync attempt {Attempt}/{Max} for [{Network}] failed, retrying in {Delay}s…",
                        attempt, maxRetries, networkName, retryDelay.TotalSeconds);
                    await Task.Delay(retryDelay, ct);
                    continue;
                }

                break;
            }
        }

        notices.Set(networkName, NoticeSource, lastError!.Message);
        if (strict)
            throw lastError;

        logger.LogWarning(lastError,
            "MFE sync for network [{Network}] failed - host at {Url} may be unreachable.",
            networkName, targetUrl);
    }
}
