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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class UpdateStackEndpointTests
{
    private readonly IOperationLauncher _launcher;
    private readonly INetworkRepository _networkRepository;
    private readonly IStackRepository _stackRepository;
    private readonly IValuesCompletenessCheck _completeness = Substitute.For<IValuesCompletenessCheck>();
    private readonly IAppRegistryRepository _registryRepository = Substitute.For<IAppRegistryRepository>();
    private readonly UpdateStackEndpoint _endpoint;

    public UpdateStackEndpointTests()
    {
        _launcher = Substitute.For<IOperationLauncher>();
        _networkRepository = Substitute.For<INetworkRepository>();
        _stackRepository = Substitute.For<IStackRepository>();

        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(OperationTestData.Queued(OperationKind.UpdateStack, "orch-demo"));

        _completeness.CheckAsync(Arg.Any<Stack>(), Arg.Any<string?>(),
                Arg.Any<IReadOnlyDictionary<string, string>?>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValuesCheckResult.None);

        _registryRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new AppRegistry { Name = "main", BaseUrl = "https://registry.local" });

        _endpoint = Factory.Create<UpdateStackEndpoint>(
            _launcher, _networkRepository, _stackRepository, _completeness,
            new VersionRulesCheck(Substitute.For<IAppRegistryClient>()), _registryRepository);

        _networkRepository.GetByNameAsync("default", Arg.Any<CancellationToken>())
            .Returns(new Network { Name = "default" });
    }

    [Fact]
    public async Task HandleAsync_Rejects_AnUnknownEnvironment()
    {
        // Moving a stack somewhere that does not exist would otherwise fail as a foreign key
        // violation after the update had already started.
        GivenStack(RegistryStack());

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(
                new UpdateStackRequest { ProjectName = "orch-demo", NetworkName = "nowhere" },
                default));

        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_QueuesTheUpdate()
    {
        GivenStack(RegistryStack());

        await _endpoint.HandleAsync(
            new UpdateStackRequest { ProjectName = "orch-demo", Version = "2.0.0" }, default);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);
        await _launcher.Received(1).LaunchAsync(
            OperationKind.UpdateStack,
            "orch-demo",
            "Demo",
            Arg.Is<UpdateStackCommandEnvelope>(c => c.Request.Version == "2.0.0"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_WhenStackDoesNotExist()
    {
        _stackRepository.GetAsync("orch-demo", Arg.Any<CancellationToken>()).Returns((Stack?)null);

        await _endpoint.HandleAsync(new UpdateStackRequest { ProjectName = "orch-demo" }, default);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_Rejects_WhenNothingWouldChange()
    {
        GivenStack(RegistryStack());

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(new UpdateStackRequest { ProjectName = "orch-demo" }, default));

        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_Rejects_AVersionUpdateOnACustomStack()
    {
        // A custom stack has no package to take a version from, so this can be answered
        // without queueing anything.
        GivenStack(new CustomStack
        {
            StackName = "Demo",
            DockerProjectName = "orch-demo",
            NetworkName = "default"
        });

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(
                new UpdateStackRequest { ProjectName = "orch-demo", Version = "2.0.0" }, default));
    }

    [Fact]
    public async Task HandleAsync_Rejects_AVersionOutsideTheReleaseChannel()
    {
        GivenStack(RegistryStack());
        _networkRepository.GetByNameAsync("default", Arg.Any<CancellationToken>())
            .Returns(new Network
            {
                Name = "default",
                AllowedVersionSuffixes = [new AllowedVersionSuffix { Suffix = "staging" }]
            });

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(
                new UpdateStackRequest { ProjectName = "orch-demo", Version = "2.0.0" }, default));
    }

    [Fact]
    public async Task HandleAsync_Rejects_AMoveOntoAnExistingStack()
    {
        // Moving to another environment gives the stack a new id; a taken one is refused here
        // rather than in the queue, so the user is told straight away.
        GivenStack(RegistryStack());
        _networkRepository.GetByNameAsync("other", Arg.Any<CancellationToken>()).Returns(new Network { Name = "other" });
        _stackRepository.GetAsync("orch-other-orch-demo", Arg.Any<CancellationToken>())
            .Returns(new CustomStack { StackName = "Taken", DockerProjectName = "orch-other-orch-demo", NetworkName = "other" });

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(new UpdateStackRequest { ProjectName = "orch-demo", NetworkName = "other" }, default));

        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_AllowsADisplayName_ThatAnotherStackAlsoUses()
    {
        // The display name is only a label; two stacks may share one.
        GivenStack(RegistryStack());

        await _endpoint.HandleAsync(new UpdateStackRequest { ProjectName = "orch-demo", StackName = "Taken" }, default);

        await _launcher.ReceivedWithAnyArgs(1).LaunchAsync(default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_AllowsARename_WhenTheNewNameIsFree()
    {
        GivenStack(RegistryStack());

        await _endpoint.HandleAsync(
            new UpdateStackRequest { ProjectName = "orch-demo", StackName = "Fresh" }, default);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);
    }

    private void GivenStack(Stack stack) =>
        _stackRepository.GetAsync("orch-demo", Arg.Any<CancellationToken>()).Returns(stack);

    private static RegistryStack RegistryStack() => new()
    {
        StackName = "Demo",
        DockerProjectName = "orch-demo",
        NetworkName = "default",
        AppRegistryId = Guid.NewGuid(),
        PackageId = "pkg",
        PackageVersion = "1.0.0"
    };
}
