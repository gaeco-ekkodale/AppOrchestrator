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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class GetComposeEndpointTests
{
    private readonly IStackRepository _stackRepository;
    private readonly IFileService _fileService;
    private readonly IStackValuesService _stackValues;
    private readonly GetCompose _endpoint;

    public GetComposeEndpointTests()
    {
        _stackRepository = Substitute.For<IStackRepository>();
        _fileService = Substitute.For<IFileService>();
        _stackValues = Substitute.For<IStackValuesService>();
        _endpoint = FastEndpoints.Factory.Create<GetCompose>(_stackRepository, _fileService, _stackValues);
    }

    [Fact]
    public async Task HandleAsync_ReturnsCompose_WhenCustomStackExists()
    {
        var stack = StackTestData.Custom("Custom");
        stack.DockerProjectName = "custom";
        _stackRepository.GetAsync("custom", Arg.Any<CancellationToken>()).Returns(stack);

        _fileService.GetInternalWorkspacePath("custom").Returns("c:/work/custom");
        _fileService.ReadComposeFileAsync("c:/work/custom", Arg.Any<CancellationToken>())
            .Returns("services: {}");
        _stackValues.GetViewAsync(stack, Arg.Any<CancellationToken>())
            .Returns(new StackValuesView(new Dictionary<string, string> { ["X"] = "1" }, ["SECRET"]));

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "custom" }, TestContext.Current.CancellationToken);

        Assert.Equal(200, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal("Custom", _endpoint.Response.StackName);
        Assert.Equal("1", _endpoint.Response.EnvConfig["X"]);
        Assert.Equal(["SECRET"], _endpoint.Response.SecretsSet);
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_WhenStackMissing()
    {
        _stackRepository.GetAsync("missing", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Stack?)null);

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "missing" }, TestContext.Current.CancellationToken);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
    }

    [Fact]
    public async Task HandleAsync_ThrowsValidationFailure_WhenStackIsRegistryManaged()
    {
        var stack = StackTestData.Managed();
        stack.DockerProjectName = "managed";
        _stackRepository.GetAsync("managed", Arg.Any<CancellationToken>()).Returns(stack);

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(new StackRouteParams { ProjectName = "managed" }, TestContext.Current.CancellationToken));
    }
}
