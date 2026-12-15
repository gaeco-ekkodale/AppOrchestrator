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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Operations;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class CreateCustomStackEndpointTests
{
    private readonly IStackDeploymentService _deploymentService;
    private readonly IOperationLauncher _launcher;
    private readonly INetworkRepository _networkRepository;
    private readonly CreateCustomStack _endpoint;

    public CreateCustomStackEndpointTests()
    {
        _deploymentService = Substitute.For<IStackDeploymentService>();
        _launcher = Substitute.For<IOperationLauncher>();
        _networkRepository = Substitute.For<INetworkRepository>();
        _endpoint = Factory.Create<CreateCustomStack>(
            _deploymentService, _launcher, _networkRepository);

        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns(new Network { Name = "prod" });
    }

    [Fact]
    public async Task HandleAsync_Rejects_AnUnknownEnvironment()
    {
        // A custom stack needs an environment just as much as a registry one: the project name
        // is derived from it and its containers are attached to that network.
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>()).Returns((Network?)null);

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(ValidRequest(), default));

        await _deploymentService.DidNotReceiveWithAnyArgs().ReserveCustomAsync(default!, default);
    }

    [Fact]
    public async Task HandleAsync_ReservesTheStack_ThenQueuesTheDeployment()
    {
        var reserved = StackTestData.Managed();
        GivenReservationSucceeds(reserved);

        await _endpoint.HandleAsync(ValidRequest(), default);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);

        await _launcher.Received(1).LaunchAsync(
            OperationKind.CreateCustomStack,
            reserved.DockerProjectName,
            reserved.StackName,
            Arg.Is<ProvisionCustomStackCommand>(c => c.ProjectName == reserved.DockerProjectName),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_PropagatesConflict_WhenTheNameIsTaken()
    {
        _deploymentService
            .ReserveCustomAsync(Arg.Any<CreateCustomStackCommand>(), Arg.Any<CancellationToken>())
            .Returns<Task<Stack>>(_ => throw new InvalidOperationException("exists"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _endpoint.HandleAsync(ValidRequest(), default));

        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(
            default, default!, default, default!, default);
    }

    private void GivenReservationSucceeds(Stack reserved)
    {
        _deploymentService
            .ReserveCustomAsync(Arg.Any<CreateCustomStackCommand>(), Arg.Any<CancellationToken>())
            .Returns(reserved);

        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(OperationTestData.Queued(OperationKind.CreateCustomStack, reserved.DockerProjectName));
    }

    private static CreateCustomStackRequest ValidRequest() => new()
    {
        StackName = "my-stack",
        ComposeContent = "services:\n  api:\n    image: demo",
        NetworkName = "prod"
    };
}
