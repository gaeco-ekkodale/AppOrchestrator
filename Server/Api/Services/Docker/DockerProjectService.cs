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
using Gaeco.AppOrchestrator.Api.Core.Exceptions;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Docker.DotNet;
using Docker.DotNet.Models;
using ContainerStateDto = Gaeco.AppOrchestrator.Api.Shared.DTOs.ContainerState;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <inheritdoc cref="IDockerProjectService"/>
public class DockerProjectService(
    ILogger<DockerProjectService> logger,
    IDockerClient dockerClient,
    IComposeOperationExecutor composeExecutor,
    IStackRepository stackRepository,
    IFileService fileService)
    : IDockerProjectService
{
    // -----------------------------------------------------------------------
    // Project-level operations
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public async Task StartProjectAsync(string projectName, CancellationToken ct = default)
    {

        var stack = await stackRepository.GetAsync(projectName, ct);

        if (stack is not null)
        {
            // Compose starts the services in depends_on order; containers that exist are started
            // as they are, with the values of their last deployment.
            await composeExecutor.ExecuteStartAsync(
                fileService.GetInternalWorkspacePath(projectName), projectName, stack.NetworkName ?? "", ct);

            return;
        }

        // External stack — start all stopped containers via Docker API.
        var containers = await GetProjectContainersAsync(projectName, all: true, ct);

        if (containers.Count == 0)
            return;

        var stopped = containers
            .Where(c => !c.State.Equals("running", StringComparison.OrdinalIgnoreCase))
            .ToList();

        await DockerCallGuard.ExecuteAsync(projectName, "start containers", () =>
            Task.WhenAll(stopped.Select(c =>
                dockerClient.Containers.StartContainerAsync(c.ID, new ContainerStartParameters(), ct))));
    }

    /// <inheritdoc/>
    public async Task StopProjectAsync(string projectName, CancellationToken ct = default)
    {
        var containers = await GetProjectContainersAsync(projectName, all: false, ct);
        if (containers.Count == 0)
            return;

        await DockerCallGuard.ExecuteAsync(projectName, "stop containers", () =>
            Task.WhenAll(containers.Select(c =>
                dockerClient.Containers.StopContainerAsync(
                    c.ID,
                    new ContainerStopParameters { WaitBeforeKillSeconds = 10 },
                    ct))));
    }

    /// <inheritdoc/>
    public async Task RestartProjectAsync(string projectName, CancellationToken ct = default)
    {

        var stack = await stackRepository.GetAsync(projectName, ct);

        if (stack is not null)
        {
            var workspacePath = fileService.GetInternalWorkspacePath(projectName);
            // Use compose up so services restart in depends_on order.
            await composeExecutor.ExecuteUpAsync(
                workspacePath, projectName, stack.NetworkName ?? "",
                "up -d --force-recreate (restart)", forceRecreate: true, ct: ct);

            return;
        }

        // External stack — restart all containers via Docker API.
        var containers = await GetProjectContainersAsync(projectName, all: true, ct);

        if (containers.Count == 0)
            throw new InvalidOperationException($"No containers found for stack '{projectName}'.");

        await DockerCallGuard.ExecuteAsync(projectName, "restart containers", () =>
            Task.WhenAll(containers.Select(c =>
                dockerClient.Containers.RestartContainerAsync(
                    c.ID,
                    new ContainerRestartParameters { WaitBeforeKillSeconds = 10 },
                    ct))));
    }

    /// <inheritdoc/>
    public async Task RemoveProjectAsync(string projectName, CancellationToken ct = default)
    {
        var containers = await GetProjectContainersAsync(projectName, all: true, ct);

        try
        {
            foreach (var container in containers)
            {
                if (container.State.Equals("running", StringComparison.OrdinalIgnoreCase))
                {
                    await dockerClient.Containers.StopContainerAsync(
                        container.ID,
                        new ContainerStopParameters { WaitBeforeKillSeconds = 10 },
                        ct);
                }

                await dockerClient.Containers.RemoveContainerAsync(
                    container.ID,
                    new ContainerRemoveParameters { RemoveVolumes = false, Force = false },
                    ct);
            }
        }
        catch (DockerApiException ex)
        {
            logger.LogError(ex, "Docker API error during container removal [{Project}]", projectName);
            throw new DockerOperationException(projectName, "stop/remove containers", DockerCallGuard.Describe(ex));
        }

        var networks = await GetProjectNetworksAsync(projectName, ct);
        foreach (var network in networks)
        {
            try
            {
                await dockerClient.Networks.DeleteNetworkAsync(network.ID, ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Could not remove network {Id}: {Error}", network.ID, ex.Message);
            }
        }
    }

    /// <inheritdoc/>
    public async Task<StackStatus> GetProjectStatusAsync(string projectName, CancellationToken ct = default)
    {
        try
        {
            var allContainers = await dockerClient.Containers.ListContainersAsync(
                new ContainersListParameters
                {
                    All = true,
                    Filters = ProjectFilter(projectName)
                },
                ct);

            // Same rules as the bulk listing, so a stack never reports one status in the
            // overview and a different one on its detail page.
            return StackStatusEvaluator.Evaluate(
                new ProjectRuntimeState(await ToRuntimeInfosAsync(allContainers, ct)));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not query Docker status for project {Project}", projectName);
            return StackStatus.Unknown;
        }
    }

    /// <inheritdoc/>
    public async Task<ProjectStatesSnapshot> GetAllProjectStatesAsync(CancellationToken ct = default)
    {
        try
        {
            // One unfiltered listing, grouped in memory, instead of a query per project.
            var containers = await dockerClient.Containers.ListContainersAsync(
                new ContainersListParameters { All = true }, ct);

            var projects = new Dictionary<string, ProjectRuntimeState>(StringComparer.Ordinal);
            foreach (var group in containers
                         .Select(c => new { Project = TryGetComposeProject(c), Container = c })
                         .Where(x => !string.IsNullOrWhiteSpace(x.Project))
                         .GroupBy(x => x.Project!, StringComparer.Ordinal))
            {
                projects[group.Key] = new ProjectRuntimeState(
                    await ToRuntimeInfosAsync(group.Select(x => x.Container).ToList(), ct));
            }

            return new ProjectStatesSnapshot(projects, DockerReachable: true);
        }
        catch (Exception ex)
        {
            // Listing must not fail outright when Docker is down — but the caller is told,
            // so "no stacks" stays distinguishable from "cannot tell".
            logger.LogWarning(ex, "Could not query Docker for project states");
            return new ProjectStatesSnapshot(
                new Dictionary<string, ProjectRuntimeState>(StringComparer.Ordinal),
                DockerReachable: false);
        }
    }

    /// <summary>
    /// Whether a container is restarted by Docker after it exits, by container id. The restart
    /// policy of a container never changes, so one inspection per container is enough.
    /// </summary>
    private static readonly ConcurrentDictionary<string, bool> RestartsAfterExit = new(StringComparer.Ordinal);

    private async Task<List<ContainerRuntimeInfo>> ToRuntimeInfosAsync(
        IList<ContainerListResponse> containers, CancellationToken ct)
    {
        var infos = new List<ContainerRuntimeInfo>(containers.Count);
        foreach (var container in containers)
        {
            var state = ContainerStatusParser.Parse(container.State, container.Status);
            var exitCode = ContainerStatusParser.ParseExitCode(container.Status);

            // The list has no restart policy; only containers that exited cleanly are inspected.
            var completedJob = state == ContainerStateDto.Exited && exitCode == 0
                && !await RestartsAfterExitAsync(container.ID, ct);

            infos.Add(new ContainerRuntimeInfo(state, exitCode, completedJob));
        }

        return infos;
    }

    private async Task<bool> RestartsAfterExitAsync(string containerId, CancellationToken ct)
    {
        if (RestartsAfterExit.TryGetValue(containerId, out var known))
            return known;

        try
        {
            var inspection = await dockerClient.Containers.InspectContainerAsync(containerId, ct);
            var restarts = inspection.HostConfig?.RestartPolicy?.Name
                is RestartPolicyKind.Always or RestartPolicyKind.UnlessStopped;

            if (RestartsAfterExit.Count > 10_000)
                RestartsAfterExit.Clear();
            RestartsAfterExit[containerId] = restarts;
            return restarts;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unknown counts as a service, as before.
            logger.LogDebug(ex, "Could not inspect container {Id}", containerId);
            return true;
        }
    }

    public async Task<HashSet<string>> ListComposeProjectNamesAsync(CancellationToken ct = default)
    {
        var containers = await dockerClient.Containers.ListContainersAsync(
            new ContainersListParameters { All = true },
            ct);

        return containers
            .Select(TryGetComposeProject)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Cast<string>()
            .ToHashSet(StringComparer.Ordinal);
    }

    // -----------------------------------------------------------------------
    // Private helpers
    // -----------------------------------------------------------------------

    private Task<IList<ContainerListResponse>> GetProjectContainersAsync(
        string projectName,
        bool all,
        CancellationToken ct) =>
        dockerClient.Containers.ListContainersAsync(
            new ContainersListParameters
            {
                All = all,
                Filters = ProjectFilter(projectName)
            },
            ct);

    private Task<IList<NetworkResponse>> GetProjectNetworksAsync(
        string projectName,
        CancellationToken ct) =>
        dockerClient.Networks.ListNetworksAsync(
            new NetworksListParameters
            {
                Filters = ProjectFilter(projectName)
            },
            ct);

    private const string ComposeProjectLabel = "com.docker.compose.project";

    private static Dictionary<string, IDictionary<string, bool>> ProjectFilter(string projectName) =>
        new()
        {
            ["label"] = new Dictionary<string, bool>
            {
                [$"{ComposeProjectLabel}={projectName}"] = true
            }
        };

    private static string? TryGetComposeProject(ContainerListResponse container) =>
        container.Labels.TryGetValue(ComposeProjectLabel, out var projectName)
            ? projectName
            : null;
}
