// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Endpoints.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Repositories;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class GetAllStacksEndpointTests
{
    private readonly IStackRepository _stackRepository;
    private readonly IDockerProjectService _dockerProjectService;
    private readonly IOperationRegistry _operationRegistry;
    private readonly GetAllStacks _endpoint;

    public GetAllStacksEndpointTests()
    {
        _stackRepository = Substitute.For<IStackRepository>();
        _dockerProjectService = Substitute.For<IDockerProjectService>();
        _operationRegistry = Substitute.For<IOperationRegistry>();
        _endpoint = FastEndpoints.Factory.Create<GetAllStacks>(
            _stackRepository, _dockerProjectService, _operationRegistry);
        EndpointTestHelper.InitializeStackMapper(_endpoint);
    }

    [Fact]
    public async Task HandleAsync_ReturnsManagedAndExternalStacks()
    {
        var managed = StackTestData.Managed();
        managed.DockerProjectName = "managed";

        _stackRepository.ListAsync(Arg.Any<CancellationToken>())
            .Returns([managed]);

        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot(
                ("managed", StackTestData.AllRunning(2)),
                ("external", StackTestData.PartiallyRunning(2))));

        await _endpoint.HandleAsync(TestContext.Current.CancellationToken);

        var result = _endpoint.Response.ToList();
        Assert.Equal(2, result.Count);
        Assert.Contains(result, x => x.DockerProjectName == "managed" && x.Status == StackStatus.Running);
        Assert.Contains(result, x => x.DockerProjectName == "external"
                                     && x.Status == StackStatus.Partial
                                     && x.Source == StackSource.External);
    }

    [Fact]
    public async Task HandleAsync_ReportsContainerCounts()
    {
        var managed = StackTestData.Managed();
        managed.DockerProjectName = "managed";

        _stackRepository.ListAsync(Arg.Any<CancellationToken>()).Returns([managed]);
        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot(("managed", StackTestData.PartiallyRunning(3))));

        await _endpoint.HandleAsync(default);

        var result = _endpoint.Response.Single();
        Assert.Equal(3, result.ContainerCount);
        Assert.Equal(1, result.RunningContainerCount);
    }

    [Fact]
    public async Task HandleAsync_QueriesDockerOnlyOnce_RegardlessOfStackCount()
    {
        // The whole point of the snapshot: listing must not scale in Docker round-trips.
        var stacks = Enumerable.Range(0, 10).Select(i =>
        {
            var stack = StackTestData.Managed();
            stack.DockerProjectName = $"managed-{i}";
            return stack;
        }).ToList();

        _stackRepository.ListAsync(Arg.Any<CancellationToken>()).Returns(stacks.Cast<Domain.Models.Stack>().ToList());
        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot());

        await _endpoint.HandleAsync(default);

        await _dockerProjectService.Received(1).GetAllProjectStatesAsync(Arg.Any<CancellationToken>());
        await _dockerProjectService.DidNotReceive()
            .GetProjectStatusAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ReturnsOnlyManaged_WhenNoExternalProjectsExist()
    {
        var managed = StackTestData.Managed();
        managed.DockerProjectName = "managed";

        _stackRepository.ListAsync(Arg.Any<CancellationToken>()).Returns([managed]);
        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot(("managed", StackTestData.AllStopped(2))));

        await _endpoint.HandleAsync(TestContext.Current.CancellationToken);

        var result = _endpoint.Response.ToList();
        Assert.Single(result);
        Assert.Equal("managed", result[0].DockerProjectName);
        Assert.Equal(StackStatus.Stopped, result[0].Status);
    }
}
