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

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;

/// <summary>
/// The parts of a container's live state that a stack's state derives from.
/// </summary>
/// <param name="State">The container's state, health already folded in.</param>
/// <param name="ExitCode">Exit code of a stopped container; <c>null</c> while running.</param>
/// <param name="IsCompletedJob">
/// Exited with 0 and Docker will not start it again (restart policy <c>no</c> or
/// <c>on-failure</c>): a one-shot job that did its work, not a missing service.
/// </param>
public record ContainerRuntimeInfo(ContainerState State, int? ExitCode, bool IsCompletedJob = false)
{
    /// <summary>Whether the container's process is up, regardless of its healthcheck.</summary>
    public bool IsUp => State is ContainerState.Running or ContainerState.Healthy
        or ContainerState.Starting or ContainerState.Unhealthy;
}

/// <summary>
/// Live state of one compose project.
/// </summary>
/// <param name="Containers">All containers of the project, running or not.</param>
public record ProjectRuntimeState(IReadOnlyList<ContainerRuntimeInfo> Containers)
{
    /// <summary>The containers that are meant to keep running: all but completed one-shot jobs.</summary>
    public IReadOnlyList<ContainerRuntimeInfo> Services => Containers.Where(c => !c.IsCompletedJob).ToList();

    /// <summary>Counts <see cref="Services"/>; a finished job is not missing.</summary>
    public int ContainerCount => Containers.Count(c => !c.IsCompletedJob);

    public int RunningCount => Containers.Count(c => c.IsUp);
}

/// <summary>
/// Live state of every compose project known to the daemon, gathered in a single call.
/// </summary>
/// <param name="Projects">Keyed by Docker Compose project name.</param>
/// <param name="DockerReachable">
/// <c>false</c> when the daemon could not be queried. Distinguishes "no stacks" from
/// "cannot tell", which the old per-project lookup collapsed into <c>Unknown</c>.
/// </param>
public record ProjectStatesSnapshot(
    IReadOnlyDictionary<string, ProjectRuntimeState> Projects,
    bool DockerReachable)
{
    /// <summary>Returns the project's state, or an empty state when it has no containers.</summary>
    public ProjectRuntimeState For(string projectName) =>
        Projects.TryGetValue(projectName, out var state) ? state : new ProjectRuntimeState([]);
}
