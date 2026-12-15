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
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Operations;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class DeleteStackEndpointTests
{
    private readonly IOperationLauncher _launcher;
    private readonly DeleteStack _endpoint;

    public DeleteStackEndpointTests()
    {
        _launcher = Substitute.For<IOperationLauncher>();
        _endpoint = FastEndpoints.Factory.Create<DeleteStack>(_launcher, Substitute.For<Gaeco.AppOrchestrator.Domain.Repositories.IStackRepository>());
    }

    [Fact]
    public async Task HandleAsync_Accepts_AndPointsAtTheOperation()
    {
        var operation = OperationTestData.Queued(OperationKind.DeleteStack, "my-stack");
        _launcher.LaunchAsync(
                OperationKind.DeleteStack, "my-stack", null,
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(operation);

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "my-stack" }, TestContext.Current.CancellationToken);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal($"/api/operations/{operation.Id}", _endpoint.HttpContext.Response.Headers.Location);
    }

    [Fact]
    public async Task HandleAsync_QueuesADeleteCommand_ForTheRequestedProject()
    {
        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(OperationTestData.Queued(OperationKind.DeleteStack, "my-stack"));

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "my-stack" }, TestContext.Current.CancellationToken);

        await _launcher.Received(1).LaunchAsync(
            OperationKind.DeleteStack,
            "my-stack",
            null,
            Arg.Is<DeleteStackCommand>(c => c.ProjectName == "my-stack"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void RouteValidator_RejectsInvalidProjectName()
    {
        var validator = new StackRouteParamsValidator();

        var result = validator.Validate(new StackRouteParams { ProjectName = "INVALID NAME" });

        Assert.False(result.IsValid);
    }
}
