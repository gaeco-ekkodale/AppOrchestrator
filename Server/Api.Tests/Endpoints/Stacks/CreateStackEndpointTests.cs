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
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Operations;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;

public class CreateStackEndpointTests
{
    private readonly IStackDeploymentService _deploymentService;
    private readonly IOperationLauncher _launcher;
    private readonly INetworkRepository _networkRepository;
    private readonly IAppRegistryRepository _registryRepository = Substitute.For<IAppRegistryRepository>();
    private readonly IValuesCompletenessCheck _completeness = Substitute.For<IValuesCompletenessCheck>();
    private readonly CreateStack _endpoint;

    public CreateStackEndpointTests()
    {
        _deploymentService = Substitute.For<IStackDeploymentService>();
        _launcher = Substitute.For<IOperationLauncher>();
        _networkRepository = Substitute.For<INetworkRepository>();
        _registryRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new AppRegistry { Name = "main", BaseUrl = "https://registry.local" });
        _completeness.CheckAsync(Arg.Any<AppRegistry>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValuesCheckResult.None);

        _endpoint = Factory.Create<CreateStack>(
            _deploymentService, _launcher, _networkRepository, _registryRepository, _completeness,
            new VersionRulesCheck(Substitute.For<IAppRegistryClient>()));

        GivenEnvironmentExists();
    }

    [Fact]
    public async Task HandleAsync_Rejects_AnUnknownEnvironment()
    {
        // Every stack goes into an environment, and a typo in its name would otherwise only
        // show up as a foreign key violation halfway through the deployment.
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>()).Returns((Network?)null);

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(ValidRequest(), default));

        await _deploymentService.DidNotReceiveWithAnyArgs().ReserveFromRegistryAsync(default!, default);
    }

    private void GivenEnvironmentExists() =>
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns(new Network { Name = "prod" });

    [Fact]
    public async Task HandleAsync_ReservesTheStack_ThenQueuesTheDeployment()
    {
        var reserved = StackTestData.Managed();
        GivenReservationSucceeds(reserved);

        await _endpoint.HandleAsync(ValidRequest(), default);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);

        // The row must exist before any container does, or a failed deployment leaves
        // containers and a workspace that no API can reach.
        Received.InOrder(() =>
        {
            _deploymentService.ReserveFromRegistryAsync(
                Arg.Any<CreateStackFromRegistryCommand>(), Arg.Any<CancellationToken>());
            _launcher.LaunchAsync(
                OperationKind.CreateStack, Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_QueuesTheProvisioningCommand_ForTheReservedProject()
    {
        var reserved = StackTestData.Managed();
        GivenReservationSucceeds(reserved);

        await _endpoint.HandleAsync(ValidRequest(), default);

        await _launcher.Received(1).LaunchAsync(
            OperationKind.CreateStack,
            reserved.DockerProjectName,
            reserved.StackName,
            Arg.Is<ProvisionRegistryStackCommand>(c =>
                c.ProjectName == reserved.DockerProjectName && c.Request.StackName == "my-stack"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_RejectsMissingRequiredValues_BeforeAnythingIsReserved()
    {
        _completeness.CheckAsync(Arg.Any<AppRegistry>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ValuesCheckResult(["DB_PASSWORD"], []));

        var ex = await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(ValidRequest(), TestContext.Current.CancellationToken));

        Assert.Contains("DB_PASSWORD", ex.Message);
        await _deploymentService.DidNotReceiveWithAnyArgs().ReserveFromRegistryAsync(default!, default);
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_WhenRegistryDoesNotExist()
    {
        _deploymentService
            .ReserveFromRegistryAsync(Arg.Any<CreateStackFromRegistryCommand>(), Arg.Any<CancellationToken>())
            .Returns<Task<Stack>>(_ => throw new KeyNotFoundException());

        await _endpoint.HandleAsync(ValidRequest(), default);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(
            default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_PropagatesConflict_WhenTheNameIsTaken()
    {
        // A duplicate name is answered before anything is queued, so the caller learns
        // immediately rather than from a job that fails a second later.
        _deploymentService
            .ReserveFromRegistryAsync(Arg.Any<CreateStackFromRegistryCommand>(), Arg.Any<CancellationToken>())
            .Returns<Task<Stack>>(_ => throw new InvalidOperationException("exists"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _endpoint.HandleAsync(ValidRequest(), default));

        await _launcher.DidNotReceiveWithAnyArgs().LaunchAsync(
            default, default!, default, default!, default);
    }

    [Fact]
    public async Task HandleAsync_RejectsAVersionOutsideTheReleaseChannel()
    {
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns(new Network
            {
                Name = "prod",
                AllowedVersionSuffixes = [new AllowedVersionSuffix { Suffix = "prod" }]
            });

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(ValidRequest(), default));

        // Nothing was reserved, so a rejected version leaves no trace.
        await _deploymentService.DidNotReceiveWithAnyArgs()
            .ReserveFromRegistryAsync(default!, default);
    }

    private void GivenReservationSucceeds(Stack reserved)
    {
        _deploymentService
            .ReserveFromRegistryAsync(Arg.Any<CreateStackFromRegistryCommand>(), Arg.Any<CancellationToken>())
            .Returns(reserved);

        _launcher.LaunchAsync(
                Arg.Any<OperationKind>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IOperationCommand>(), Arg.Any<CancellationToken>())
            .Returns(OperationTestData.Queued(OperationKind.CreateStack, reserved.DockerProjectName));
    }

    private static CreateStackRequest ValidRequest() => new()
    {
        StackName = "my-stack",
        RegistryId = Guid.NewGuid(),
        PackageId = "demo/pkg",
        Version = "1.0.0",
        NetworkName = "prod"
    };
}
