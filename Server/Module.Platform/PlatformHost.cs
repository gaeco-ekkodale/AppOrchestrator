// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Docker.DotNet;
using Docker.DotNet.Models;

namespace Gaeco.AppOrchestrator.Module.Platform;

/// <summary>A running platform host: its base URL inside the network, the key from its label and its Compose project.</summary>
/// <param name="Url">The base URL inside the environment's network.</param>
/// <param name="Key">The value of <see cref="PlatformHost.KeyLabel"/>; <c>null</c> when the label is missing or empty.</param>
/// <param name="Project">The value of <c>com.docker.compose.project</c>; <c>null</c> when the host was not started by Compose.</param>
public sealed record PlatformHostEndpoint(string Url, string? Key, string? Project = null);

/// <summary>The orchestrator cannot sign in at the platform host: it carries no key, or it refuses its key.</summary>
public sealed class PlatformHostKeyException(string message) : HttpRequestException(message);

/// <summary>
/// The platform host of an environment: the one container in the environment's network with
/// the label <c>orchestrator.platform=true</c>. It carries its key in <c>orchestrator.platform.key</c>;
/// every call sends it as header <c>X-Platform-Key</c>.
/// </summary>
public static class PlatformHost
{
    public const string HostLabel = "orchestrator.platform";

    public const string KeyLabel = "orchestrator.platform.key";

    public const string KeyHeader = "X-Platform-Key";

    private const string ComposeProjectLabel = "com.docker.compose.project";

    public static bool IsHost(IEnumerable<KeyValuePair<string, string>> labels)
        => labels.Any(l => l.Key == HostLabel && string.Equals(l.Value, "true", StringComparison.OrdinalIgnoreCase));

    /// <returns>The host, or why there is none.</returns>
    public static (PlatformHostEndpoint? Host, string? Error) Resolve(IEnumerable<ContainerListResponse> containers, string networkName)
    {
        var hosts = containers
            .Where(c => c.NetworkSettings?.Networks?.ContainsKey(networkName) == true)
            .Where(c => c.Labels is not null && IsHost(c.Labels))
            .ToList();

        return hosts.Count switch
        {
            0 => (null, $"no container with the label '{HostLabel}=true' runs in the network '{networkName}'."),
            > 1 => (null, $"several containers with the label '{HostLabel}=true' run in the network '{networkName}'; expected one."),
            _ => (new PlatformHostEndpoint(InternalUrl(hosts[0]), KeyOf(hosts[0].Labels), ProjectOf(hosts[0].Labels)), null)
        };
    }

    /// <summary>The key of a host container's labels; <c>null</c> when it has none.</summary>
    public static string? KeyOf(IDictionary<string, string> labels)
        => labels.TryGetValue(KeyLabel, out var key) && !string.IsNullOrWhiteSpace(key) ? key : null;

    private static string? ProjectOf(IDictionary<string, string> labels)
        => labels.TryGetValue(ComposeProjectLabel, out var project) && !string.IsNullOrWhiteSpace(project) ? project : null;

    /// <summary>What to tell when the host carries no key.</summary>
    public static string MissingKey(string networkName)
        => $"The platform host of '{networkName}' has no label '{KeyLabel}', so the orchestrator cannot sign in there. " +
           $"Deploy the platform host again with its key in that label.";

    /// <summary>What to tell when the host answers 401 to the key of its label.</summary>
    public static string RefusedKey(string networkName)
        => $"The platform host of '{networkName}' refused the key of its label '{KeyLabel}' (401). " +
           $"The label and the host's own setting must hold the same key; deploy the platform host again.";

    /// <summary>
    /// Docker DNS resolves a container by its name, which is unique even when several stacks in
    /// the network use the same service name.
    /// </summary>
    public static string InternalUrl(ContainerListResponse container)
    {
        var containerName = container.Names?.FirstOrDefault()?.TrimStart('/');

        var firstTcpPort = container.Ports?.FirstOrDefault(p =>
            string.Equals(p.Type, "tcp", StringComparison.OrdinalIgnoreCase) && p.PrivatePort > 0);

        return firstTcpPort is not null
            ? $"http://{containerName}:{firstTcpPort.PrivatePort}"
            : $"http://{containerName}";
    }
}

/// <summary>Finds the running platform host of an environment.</summary>
public interface IPlatformHostLocator
{
    /// <returns>The host, or why there is none.</returns>
    Task<(PlatformHostEndpoint? Host, string? Error)> FindAsync(string networkName, CancellationToken ct);
}

internal sealed class PlatformHostLocator(IDockerClient dockerClient) : IPlatformHostLocator
{
    public async Task<(PlatformHostEndpoint? Host, string? Error)> FindAsync(string networkName, CancellationToken ct)
    {
        var running = await dockerClient.Containers.ListContainersAsync(new ContainersListParameters(), ct);
        return PlatformHost.Resolve(running, networkName);
    }
}
