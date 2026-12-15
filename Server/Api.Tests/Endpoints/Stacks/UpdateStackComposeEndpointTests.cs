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
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Operations;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class UpdateStackComposeEndpointTests
{
    private readonly IOperationLauncher _launcher;
    private readonly IStackRepository _stackRepository;
    private readonly UpdateStackComposeEndpoint _endpoint;

    public UpdateStackComposeEndpointTests()
    {
        _launcher = Substitute.For<IOperationLauncher>();
        _stackRepository = Substitute.For<IStackRepository>();

        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(OperationTestData.Queued(OperationKind.UpdateStackCompose, "orch-demo"));

        _endpoint = Factory.Create<UpdateStackComposeEndpoint>(_launcher, _stackRepository);
    }

    [Fact]
    public async Task HandleAsync_QueuesTheComposeUpdate()
    {
        GivenCustomStack();

        await _endpoint.HandleAsync(ValidRequest(), default);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);
        await _launcher.Received(1).LaunchAsync(
            OperationKind.UpdateStackCompose,
            "orch-demo",
            "Demo",
            Arg.Is<UpdateStackComposeCommandEnvelope>(c => c.Request.ComposeContent.Contains("image")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_WhenStackDoesNotExist()
    {
        _stackRepository.GetAsync("orch-demo", Arg.Any<CancellationToken>()).Returns((Stack?)null);

        await _endpoint.HandleAsync(ValidRequest(), default);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_Rejects_ARegistryManagedStack()
    {
        // Its compose file comes from the package, so an edit here would be silently
        // overwritten by the next version update.
        _stackRepository.GetAsync("orch-demo", Arg.Any<CancellationToken>())
            .Returns(new RegistryStack
            {
                StackName = "Demo",
                DockerProjectName = "orch-demo",
                NetworkName = "default",
                AppRegistryId = Guid.NewGuid(),
                PackageId = "pkg",
                PackageVersion = "1.0.0"
            });

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(ValidRequest(), default));

        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(default, default!, default, default!, default);
    }

    private void GivenCustomStack() =>
        _stackRepository.GetAsync("orch-demo", Arg.Any<CancellationToken>())
            .Returns(new CustomStack
            {
                StackName = "Demo",
                DockerProjectName = "orch-demo",
                NetworkName = "default"
            });

    private static UpdateStackComposeRequest ValidRequest() => new()
    {
        ProjectName = "orch-demo",
        ComposeContent = "services:\n  api:\n    image: demo",
        EnvConfig = new Dictionary<string, string> { ["A"] = "B" }
    };
}
