// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

internal static class StackTestData
{
    public static RegistryStack Managed(string name = "My Stack")
    {
        return new RegistryStack
        {
            Id = Guid.NewGuid(),
            StackName = name,
            DockerProjectName = "my-stack",
            AppRegistryId = Guid.NewGuid(),
            PackageId = "demo/pkg",
            PackageVersion = "1.0.0",
            NetworkName = "prod",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public static CustomStack Custom(string name = "My Custom Stack")
    {
        return new CustomStack
        {
            Id = Guid.NewGuid(),
            StackName = name,
            DockerProjectName = "my-custom-stack",
            NetworkName = "dev",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }

    // -----------------------------------------------------------------------
    // Live Docker state
    // -----------------------------------------------------------------------

    /// <summary>Builds a snapshot from project name / container-state pairs.</summary>
    public static ProjectStatesSnapshot Snapshot(
        params (string ProjectName, ProjectRuntimeState State)[] projects)
        => new(
            projects.ToDictionary(p => p.ProjectName, p => p.State, StringComparer.Ordinal),
            DockerReachable: true);

    public static ProjectRuntimeState AllRunning(int count, ContainerState state = ContainerState.Running)
        => new(Enumerable.Range(0, count)
            .Select(_ => new ContainerRuntimeInfo(state, null))
            .ToList());

    public static ProjectRuntimeState AllStopped(int count, int exitCode = 0)
        => new(Enumerable.Range(0, count)
            .Select(_ => new ContainerRuntimeInfo(ContainerState.Exited, exitCode))
            .ToList());

    /// <summary>One container running, the rest stopped.</summary>
    public static ProjectRuntimeState PartiallyRunning(int count)
        => new(Enumerable.Range(0, count)
            .Select(i => i == 0
                ? new ContainerRuntimeInfo(ContainerState.Running, null)
                : new ContainerRuntimeInfo(ContainerState.Exited, 0))
            .ToList());
}
