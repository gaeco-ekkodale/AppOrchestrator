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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class GetStackEndpointTests
{
    private readonly IStackRepository _stackRepository;
    private readonly IDockerProjectService _dockerProjectService;
    private readonly IStackValuesService _stackValues;
    private readonly IOperationRegistry _operationRegistry;
    private readonly GetStack _endpoint;

    public GetStackEndpointTests()
    {
        _stackRepository = Substitute.For<IStackRepository>();
        _dockerProjectService = Substitute.For<IDockerProjectService>();
        _stackValues = Substitute.For<IStackValuesService>();
        _operationRegistry = Substitute.For<IOperationRegistry>();
        _endpoint = FastEndpoints.Factory.Create<GetStack>(
            _stackRepository, _dockerProjectService, _stackValues, _operationRegistry,
            new StackLifecycleDispatcher([], Substitute.For<ILogger<StackLifecycleDispatcher>>()));
    }

    [Fact]
    public async Task HandleAsync_ReturnsManagedStack_WhenPersistedStackExists()
    {
        var stack = StackTestData.Managed();
        stack.DockerProjectName = "managed";

        _stackRepository.GetAsync("managed", Arg.Any<CancellationToken>()).Returns(stack);
        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot(("managed", StackTestData.AllRunning(2))));

        _stackValues.GetViewAsync(stack, Arg.Any<CancellationToken>())
            .Returns(new StackValuesView(new Dictionary<string, string> { ["A"] = "1" }, ["DB_PASSWORD"]));

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "managed" }, TestContext.Current.CancellationToken);

        Assert.Equal(200, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal(StackStatus.Running, _endpoint.Response.Status);
        Assert.Equal("1", _endpoint.Response.EnvConfig!["A"]);
        Assert.Equal(["DB_PASSWORD"], _endpoint.Response.SecretsSet);
    }

    [Fact]
    public async Task HandleAsync_ReturnsExternalStack_WhenOnlyDockerProjectExists()
    {
        _stackRepository.GetAsync("external", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Stack?)null);

        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot(("external", StackTestData.AllStopped(1))));

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "external" }, TestContext.Current.CancellationToken);

        Assert.Equal(200, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal(StackSource.External, _endpoint.Response.Source);
        Assert.Equal(StackStatus.Stopped, _endpoint.Response.Status);
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_WhenNeitherManagedNorDockerProjectExists()
    {
        _stackRepository.GetAsync("missing", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Stack?)null);

        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot());

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "missing" }, TestContext.Current.CancellationToken);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
    }
}
