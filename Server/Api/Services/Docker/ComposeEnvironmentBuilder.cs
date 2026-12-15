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
using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Options;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <inheritdoc cref="IComposeEnvironmentBuilder"/>
public class ComposeEnvironmentBuilder(
    IOptions<OrchestratorOptions> options,
    INetworkRepository networkRepo,
    IFileService fileService,
    IStackValuesService stackValues,
    IValueProtector protector)
    : IComposeEnvironmentBuilder
{
    private readonly OrchestratorOptions _options = options.Value;

    /// <inheritdoc/>
    public async Task<Dictionary<string, string>> BuildAsync(
        string projectName,
        string networkName,
        CancellationToken ct = default)
    {
        // Resolve the host-side workspace path so the Docker daemon can create bind-mount
        // volumes at the correct host location. Backslashes are normalised to forward slashes
        // so Docker Compose V2 on Linux recognises the Windows drive prefix (e.g. C:/...) as
        // an absolute path and does not prepend the project directory.
        var hostWorkspacePath = await fileService.GetHostWorkspacePath(projectName, ct);
        var volumeBasePath = hostWorkspacePath.Replace('\\', '/');

        // The stack's own values go in first, so system values and shared variables win over
        // a stack value of the same name.
        var env = await stackValues.GetCurrentAsync(projectName, ct);

        // A field of the env schema the stack leaves unset runs with the schema's default.
        var schema = await fileService.ReadEnvSchemaAsync(fileService.GetInternalWorkspacePath(projectName), ct);
        foreach (var field in schema.Where(f => f.HasDefault))
        {
            if (!env.TryGetValue(field.Name, out var value) || string.IsNullOrEmpty(value))
                env[field.Name] = field.DefaultValue!;
        }

        env[IComposeEnvironmentBuilder.Keys.StackName] = projectName;
        env[IComposeEnvironmentBuilder.Keys.TraefikNetwork] = _options.TraefikNetwork;
        env[IComposeEnvironmentBuilder.Keys.DockerHost] = NormaliseDockerHost(_options.DockerHostUri);
        env[IComposeEnvironmentBuilder.Keys.VolumeBasePath] = volumeBasePath + "/volumes";
        env[IComposeEnvironmentBuilder.Keys.PackageFilesDir] = volumeBasePath + "/package_files";

        if (!string.IsNullOrEmpty(networkName))
        {
            env[IComposeEnvironmentBuilder.Keys.EnvironmentNetwork] = networkName;

            // Resolve shared environment variables defined on the network entity.
            var network = await networkRepo.GetByNameAsync(networkName, ct);
            if (network is not null)
            {
                foreach (var (name, value) in SharedVariables.Resolve(network, protector))
                    env[name] = value;
            }
        }

        return env;
    }

    /// <summary>
    /// Normalises the Docker host URI for Windows named pipes.
    /// Docker CLI expects <c>npipe:////./pipe/…</c> with four slashes.
    /// </summary>
    private static string NormaliseDockerHost(string dockerHost)
    {
        if (dockerHost.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase) &&
            !dockerHost.StartsWith("npipe:////", StringComparison.OrdinalIgnoreCase))
            return dockerHost.Replace("npipe://", "npipe:////");

        return dockerHost;
    }
}
