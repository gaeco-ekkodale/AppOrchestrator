// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Docker;

public class ContainerStatusParserTests
{
    [Theory]
    [InlineData("running", "Up 3 days", ContainerState.Running)]
    [InlineData("running", "Up 2 hours (healthy)", ContainerState.Healthy)]
    [InlineData("running", "Up 2 hours (health: healthy)", ContainerState.Healthy)]
    [InlineData("running", "Up 10 minutes (unhealthy)", ContainerState.Unhealthy)]
    [InlineData("running", "Up 5 seconds (health: starting)", ContainerState.Starting)]
    [InlineData("exited", "Exited (0) 2 minutes ago", ContainerState.Exited)]
    [InlineData("created", "Created", ContainerState.Created)]
    [InlineData("restarting", "Restarting (1) 5 seconds ago", ContainerState.Restarting)]
    [InlineData("paused", "Up 2 hours (Paused)", ContainerState.Paused)]
    [InlineData("dead", "Dead", ContainerState.Dead)]
    [InlineData("removing", "Removal In Progress", ContainerState.Removing)]
    [InlineData("Running", "Up 1 hour", ContainerState.Running)]
    [InlineData("something-new", "", ContainerState.Unknown)]
    [InlineData(null, null, ContainerState.Unknown)]
    public void Parse_FoldsHealthIntoTheLifecycleState(string? state, string? status, ContainerState expected)
        => Assert.Equal(expected, ContainerStatusParser.Parse(state, status));

    [Fact]
    public void Parse_IgnoresHealthOfStoppedContainers()
    {
        // A stale "(unhealthy)" on an exited container must not outrank the fact that it stopped.
        Assert.Equal(ContainerState.Exited,
            ContainerStatusParser.Parse("exited", "Exited (1) 5 minutes ago (unhealthy)"));
    }

    [Theory]
    [InlineData("Exited (137) 3 minutes ago", 137)]
    [InlineData("Exited (0) 2 minutes ago", 0)]
    [InlineData("Up 2 hours (healthy)", null)]
    [InlineData("Restarting (1) 5 seconds ago", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseExitCode_OnlyReportsCodesOfExitedContainers(string? status, int? expected)
        => Assert.Equal(expected, ContainerStatusParser.ParseExitCode(status));
}
