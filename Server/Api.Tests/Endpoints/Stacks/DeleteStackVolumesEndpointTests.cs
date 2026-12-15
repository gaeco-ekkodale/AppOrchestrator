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

public class DeleteStackVolumesEndpointTests
{
    private readonly IOperationLauncher _launcher;
    private readonly DeleteStackVolumes _endpoint;

    public DeleteStackVolumesEndpointTests()
    {
        _launcher = Substitute.For<IOperationLauncher>();
        _endpoint = FastEndpoints.Factory.Create<DeleteStackVolumes>(_launcher, Substitute.For<Gaeco.AppOrchestrator.Domain.Repositories.IStackRepository>());
    }

    [Fact]
    public async Task HandleAsync_Accepts_AndQueuesAVolumeRemoval()
    {
        var operation = OperationTestData.Queued(OperationKind.DeleteStackVolumes, "my-stack");
        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(operation);

        await _endpoint.HandleAsync(new StackRouteParams { ProjectName = "my-stack" }, default);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);
        await _launcher.Received(1).LaunchAsync(
            OperationKind.DeleteStackVolumes,
            "my-stack",
            null,
            Arg.Is<DeleteStackVolumesCommand>(c => c.ProjectName == "my-stack"),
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
