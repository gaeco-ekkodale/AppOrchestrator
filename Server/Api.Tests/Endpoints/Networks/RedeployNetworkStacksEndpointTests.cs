// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Endpoints.Networks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Networks;

public class RedeployNetworkStacksEndpointTests
{
    private readonly INetworkRepository _networks = Substitute.For<INetworkRepository>();
    private readonly IDockerProjectService _docker = Substitute.For<IDockerProjectService>();
    private readonly IOperationLauncher _launcher = Substitute.For<IOperationLauncher>();
    private readonly RedeployNetworkStacks _endpoint;

    private readonly Dictionary<string, ProjectRuntimeState> _states = new(StringComparer.Ordinal);

    public RedeployNetworkStacksEndpointTests()
    {
        _docker.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(_ => new ProjectStatesSnapshot(_states, true));

        var registry = Substitute.For<IOperationRegistry>();
        registry.GetLatestByProject().Returns(new Dictionary<string, OperationDTO>());

        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ => new OperationDTO { Id = Guid.NewGuid() });

        _endpoint = FastEndpoints.Factory.Create<RedeployNetworkStacks>(
            _networks, _docker, registry, _launcher);
    }

    [Fact]
    public async Task ARunningStack_IsQueued()
    {
        Given(Running("orch-prod-a"));

        await _endpoint.HandleAsync(Request("orch-prod-a"), default);

        Assert.Equal("orch-prod-a", Assert.Single(_endpoint.Response.Operations).DockerProjectName);
        Assert.Empty(_endpoint.Response.Skipped);
    }

    [Fact]
    public async Task AStoppedStack_IsSkipped_RatherThanStarted()
    {
        // "compose up -d" starts what it touches. A stack somebody stopped on purpose must not
        // come back up as a side effect of a variable change.
        Given(Stopped("orch-prod-a"));

        await _endpoint.HandleAsync(Request("orch-prod-a"), default);

        Assert.Empty(_endpoint.Response.Operations);
        Assert.Equal("orch-prod-a", Assert.Single(_endpoint.Response.Skipped).DockerProjectName);
    }

    [Fact]
    public async Task AStoppedStack_IsQueued_WhenTheCallerAsksForIt()
    {
        Given(Stopped("orch-prod-a"));

        var request = Request("orch-prod-a");
        request.IncludeStopped = true;

        await _endpoint.HandleAsync(request, default);

        Assert.Single(_endpoint.Response.Operations);
    }

    [Fact]
    public async Task ABusyStack_IsSkipped_AndTheRestStillGoes()
    {
        // Asking for a whole environment at once means some of it may be in use. Failing the
        // request over one stack would leave the caller unable to redeploy the others.
        Given(Running("orch-prod-a"), Running("orch-prod-b"));

        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), "orch-prod-a", Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns<OperationDTO>(_ => throw new InvalidOperationException("Another operation is already running."));

        await _endpoint.HandleAsync(Request("orch-prod-a", "orch-prod-b"), default);

        Assert.Equal("orch-prod-b", Assert.Single(_endpoint.Response.Operations).DockerProjectName);
        Assert.Equal("orch-prod-a", Assert.Single(_endpoint.Response.Skipped).DockerProjectName);
    }

    [Fact]
    public async Task AStackFromAnotherEnvironment_IsRefused()
    {
        // Guards against a stale page redeploying a stack that has since been moved.
        Given(Running("orch-prod-a"));

        await Assert.ThrowsAnyAsync<Exception>(
            () => _endpoint.HandleAsync(Request("orch-other-x"), default));
    }

    [Fact]
    public async Task AnUnknownEnvironment_IsNotFound()
    {
        _networks.GetByNameAsync("nope", Arg.Any<CancellationToken>()).Returns((Network?)null);

        await _endpoint.HandleAsync(
            new RedeployNetworkStacksRequest { Name = "nope", DockerProjectNames = ["orch-x"] },
            default);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
    }

    [Fact]
    public async Task TheSameStackNamedTwice_IsQueuedOnce()
    {
        Given(Running("orch-prod-a"));

        await _endpoint.HandleAsync(Request("orch-prod-a", "orch-prod-a"), default);

        Assert.Single(_endpoint.Response.Operations);
    }

    private static RedeployNetworkStacksRequest Request(params string[] projectNames) =>
        new() { Name = "prod", DockerProjectNames = [.. projectNames] };

    private void Given(params (string ProjectName, ProjectRuntimeState State)[] stacks)
    {
        var network = new Network { Name = "prod" };

        foreach (var (projectName, state) in stacks)
        {
            network.Stacks.Add(new CustomStack
            {
                StackName = projectName,
                DockerProjectName = projectName,
                NetworkName = "prod"
            });

            _states[projectName] = state;
        }

        _networks.GetByNameAsync("prod", Arg.Any<CancellationToken>()).Returns(network);
    }

    private static (string, ProjectRuntimeState) Running(string projectName) =>
        (projectName, new ProjectRuntimeState([
            new ContainerRuntimeInfo(ContainerState.Running, null)
        ]));

    private static (string, ProjectRuntimeState) Stopped(string projectName) =>
        (projectName, new ProjectRuntimeState([
            new ContainerRuntimeInfo(ContainerState.Exited, 0)
        ]));
}
