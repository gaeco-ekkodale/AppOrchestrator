// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;
using Gaeco.AppOrchestrator.Api.Core.Exceptions;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <inheritdoc cref="IComposeOperationExecutor"/>
public class ComposeOperationExecutor(
    IComposeEnvironmentBuilder envBuilder,
    IDockerComposeCommandRunner commandRunner,
    IStackRepository stackRepository,
    INetworkRepository networkRepository,
    DeploymentTransaction transaction,
    IFileService fileService,
    ILogger<ComposeOperationExecutor> logger)
    : IComposeOperationExecutor
{
    private const string ComposeFileName = "docker-compose.yml";

    /// <inheritdoc/>
    public Task ExecuteUpAsync(
        string workspacePath,
        string projectName,
        string networkName,
        string operation,
        bool forceRecreate = false,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
        => ExecuteUpAsync(workspacePath, projectName, networkName, operation,
            forceRecreate ? ComposeRecreate.Always : ComposeRecreate.WhenChanged, progress, ct);

    /// <inheritdoc/>
    public async Task ExecuteUpAsync(
        string workspacePath,
        string projectName,
        string networkName,
        string operation,
        ComposeRecreate recreate,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default)
    {
        var env = await envBuilder.BuildAsync(projectName, networkName, ct);
        var composeFiles = await ApplyHookVariablesAsync(workspacePath, projectName, networkName, env, ct);

        var result = await commandRunner.RunComposeUpAsync(
            workspacePath,
            projectName,
            env,
            recreate,
            composeFiles,
            progress: progress,
            ct: ct);

        if (result.ExitCode == 0)
        {
            await RecordDeploymentAsync(projectName, networkName);
            return;
        }

        ThrowFailure(projectName, operation, result);
    }

    /// <inheritdoc/>
    public async Task ExecuteStartAsync(string workspacePath, string projectName, string networkName, CancellationToken ct = default)
    {
        var env = await envBuilder.BuildAsync(projectName, networkName, ct);
        var result = await commandRunner.RunComposeUpAsync(workspacePath, projectName, env, ComposeRecreate.Never, ct: ct);

        if (result.ExitCode != 0)
            ThrowFailure(projectName, "up -d --no-recreate (start)", result);
    }

    private void ThrowFailure(string projectName, string operation, DockerComposeCommandResult result)
    {
        logger.LogError("docker compose {Operation} failed [{Project}] (exit {Code}): {Stderr}",
            operation, projectName, result.ExitCode, result.Stderr);

        // Hand back everything Docker said — stderr, stdout and the exit code — so the caller
        // can show the real reason rather than a generic failure notice.
        throw new DockerOperationException(
            projectName,
            operation,
            result.Stderr.TrimEnd(),
            result.Stdout.TrimEnd(),
            result.ExitCode,
            result.Command);
    }

    /// <summary>
    /// Asks the lifecycle hooks for the variables of the stack's services and writes the override
    /// that sets them. The values only go into <paramref name="env"/>, never to disk.
    /// </summary>
    /// <returns>The compose files to run with, or <c>null</c> for the plain compose file.</returns>
    private async Task<IReadOnlyList<string>?> ApplyHookVariablesAsync(
        string workspacePath, string projectName, string networkName, Dictionary<string, string> env, CancellationToken ct)
    {
        var stack = transaction.HasHooks ? await stackRepository.GetAsync(projectName, ct) : null;
        if (stack is null)
        {
            await fileService.WriteComposeOverrideAsync(workspacePath, null, ct);
            return null;
        }

        var services = await ReadServicesAsync(workspacePath, projectName, env, ct);
        var variables = await transaction.PrepareAsync(
            stack, networkName, services, ct, fileService.GetPackageFilesPath(workspacePath));

        var (yaml, values) = ComposeOverride.Build(variables, services.Keys.ToList());
        await fileService.WriteComposeOverrideAsync(workspacePath, yaml, ct);
        if (yaml is null)
            return null;

        foreach (var (name, value) in values)
            env[name] = value;
        return [ComposeFileName, ComposeOverride.FileName];
    }

    /// <summary>The services of the compose file with their labels, variables resolved.</summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ReadServicesAsync(
        string workspacePath, string projectName, Dictionary<string, string> env, CancellationToken ct)
    {
        var result = await commandRunner.RunComposeConfigAsync(workspacePath, projectName, env, ct);
        if (result.ExitCode != 0)
            throw new DockerOperationException(
                projectName, "config", result.Stderr.TrimEnd(), string.Empty, result.ExitCode, result.Command);

        var services = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        using var document = JsonDocument.Parse(result.Stdout);
        if (!document.RootElement.TryGetProperty("services", out var definitions))
            return services;

        foreach (var service in definitions.EnumerateObject())
        {
            var labels = new Dictionary<string, string>(StringComparer.Ordinal);
            if (service.Value.TryGetProperty("labels", out var serviceLabels) && serviceLabels.ValueKind == JsonValueKind.Object)
            {
                foreach (var label in serviceLabels.EnumerateObject())
                    labels[label.Name] = label.Value.ToString();
            }

            services[service.Name] = labels;
        }

        return services;
    }

    /// <summary>
    /// Records that the stack now runs with the environment's current shared variables.
    ///
    /// Here rather than in the callers because this is the one place that knows a compose up
    /// actually succeeded - deploy, update, redeploy and restart all come through it, and every
    /// one of them re-applies the environment. A plain start does not. Leaving it to each caller is how
    /// one of them ends up forgetting and a freshly deployed stack claims to be out of date.
    ///
    /// Not cancellable: the containers are already running with these variables, so the record
    /// has to match reality even if the caller has walked away.
    /// </summary>
    private async Task RecordDeploymentAsync(string projectName, string networkName)
    {
        try
        {
            var stack = await stackRepository.GetAsync(projectName, CancellationToken.None);

            // No row means an external stack the orchestrator only observes. Nothing to record.
            if (stack is null)
                return;

            stack.DeployedNetworkVariablesVersion = string.IsNullOrEmpty(networkName)
                ? null
                : (await networkRepository.GetByNameAsync(networkName, CancellationToken.None))?.VariablesVersion;

            stack.LastDeployedAt = DateTime.UtcNow;

            await stackRepository.UpdateAsync(stack, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The deployment worked; failing the caller over bookkeeping would turn a success
            // into an error the user cannot act on. Worst case the stack looks out of date.
            logger.LogWarning(ex, "Could not record the deployment of {Project}.", projectName);
        }
    }
}
