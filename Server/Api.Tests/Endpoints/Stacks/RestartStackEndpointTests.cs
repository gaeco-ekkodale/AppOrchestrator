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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class RestartStackEndpointTests
{
    private readonly IOperationLauncher _launcher;
    private readonly RestartStack _endpoint;

    public RestartStackEndpointTests()
    {
        _launcher = Substitute.For<IOperationLauncher>();
        _endpoint = FastEndpoints.Factory.Create<RestartStack>(_launcher);
    }

    [Fact]
    public async Task HandleAsync_Accepts_AndPointsAtTheOperation()
    {
        var operation = OperationTestData.Queued(OperationKind.RestartStack, "my-stack");
        _launcher.LaunchAsync(
                OperationKind.RestartStack, "my-stack", null, Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(operation);

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "my-stack" }, TestContext.Current.CancellationToken);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);

        // A client that follows Location keeps working as more endpoints move onto the queue.
        Assert.Equal($"/api/operations/{operation.Id}", _endpoint.HttpContext.Response.Headers.Location);
    }

    [Fact]
    public async Task HandleAsync_QueuesARestartCommand_ForTheRequestedProject()
    {
        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(OperationTestData.Queued(OperationKind.RestartStack, "my-stack"));

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "my-stack" }, default);

        await _launcher.Received(1).LaunchAsync(
            OperationKind.RestartStack,
            "my-stack",
            null,
            Arg.Is<RestartStackCommand>(c => c.ProjectName == "my-stack"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_PropagatesConflict_WhenTheStackIsBusy()
    {
        // Surfaces as 409 through the exception middleware, so the caller learns straight away
        // instead of waiting behind a queue it cannot see.
        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns<Task<OperationDTO>>(_ => throw new InvalidOperationException("already running"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _endpoint.HandleAsync(new StackRouteParams { ProjectName = "my-stack" }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void RouteValidator_RejectsInvalidProjectName()
    {
        var validator = new StackRouteParamsValidator();

        var result = validator.Validate(new StackRouteParams { ProjectName = "INVALID NAME" });

        Assert.False(result.IsValid);
    }
}
