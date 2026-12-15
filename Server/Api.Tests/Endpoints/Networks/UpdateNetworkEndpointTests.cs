// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Endpoints.Networks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Gaeco.AppOrchestrator.Api.Services;
using Microsoft.AspNetCore.DataProtection;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Networks;

public class UpdateNetworkEndpointTests
{
    private readonly INetworkRepository _networkRepository;
    private readonly IDockerProjectService _dockerProjectService;
    private readonly ValueProtector _protector = new(new EphemeralDataProtectionProvider());
    private readonly UpdateNetwork _endpoint;

    public UpdateNetworkEndpointTests()
    {
        _networkRepository = Substitute.For<INetworkRepository>();
        _dockerProjectService = Substitute.For<IDockerProjectService>();

        _dockerProjectService.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(new ProjectStatesSnapshot(new Dictionary<string, ProjectRuntimeState>(), true));

        var registry = Substitute.For<IOperationRegistry>();
        registry.GetLatestByProject().Returns(new Dictionary<string, OperationDTO>());

        _endpoint = FastEndpoints.Factory.Create<UpdateNetwork>(
            _networkRepository, _dockerProjectService, registry, _protector);

        NetworkEndpointTestHelper.InitializeNetworkMapper(_endpoint);
    }

    [Fact]
    public async Task HandleAsync_LeavesEverythingItWasNotAskedToChange()
    {
        // The environment page saves each tab on its own, so saving the version policy must
        // not wipe the shared variables.
        var network = Given("prod");
        network.EnvironmentVariables = [new EnvironmentVariable { Name = "DB_HOST", Value = "db" }];

        await _endpoint.HandleAsync(
            new UpdateNetworkRequest { Name = "prod", AllowedVersionSuffixes = ["staging"] },
            default);

        Assert.Equal("DB_HOST", Assert.Single(network.EnvironmentVariables).Name);
        Assert.Equal("staging", Assert.Single(network.AllowedVersionSuffixes).Suffix);
    }

    [Fact]
    public async Task HandleAsync_ReplacesTheVariables_WhenTheyAreSupplied()
    {
        var network = Given("prod");
        network.EnvironmentVariables = [new EnvironmentVariable { Name = "OLD", Value = "1" }];

        await _endpoint.HandleAsync(
            new UpdateNetworkRequest
            {
                Name = "prod",
                EnvironmentVariables = [new EnvironmentVariableInput { Name = "NEW", Value = "2" }]
            },
            default);

        Assert.Equal("NEW", Assert.Single(network.EnvironmentVariables).Name);
    }

    [Fact]
    public async Task HandleAsync_ClearsTheVariables_WhenAnEmptyListIsSupplied()
    {
        // An empty list is a decision; a missing one is not. The two have to stay distinct.
        var network = Given("prod");
        network.EnvironmentVariables = [new EnvironmentVariable { Name = "OLD", Value = "1" }];

        await _endpoint.HandleAsync(
            new UpdateNetworkRequest { Name = "prod", EnvironmentVariables = [] },
            default);

        Assert.Empty(network.EnvironmentVariables);
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_ForAnUnknownEnvironment()
    {
        _networkRepository.GetByNameAsync("nope", Arg.Any<CancellationToken>()).Returns((Network?)null);

        await _endpoint.HandleAsync(new UpdateNetworkRequest { Name = "nope" }, default);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
    }


    [Fact]
    public async Task ChangingAVariable_BumpsTheVersion_AndSaysSo()
    {
        var network = Given("prod");
        network.EnvironmentVariables = [new EnvironmentVariable { Name = "DB_HOST", Value = "old" }];

        await _endpoint.HandleAsync(
            new UpdateNetworkRequest
            {
                Name = "prod",
                EnvironmentVariables = [new EnvironmentVariableInput { Name = "DB_HOST", Value = "new" }]
            },
            default);

        Assert.Equal(2, network.VariablesVersion);
        Assert.True(_endpoint.Response.VariablesChanged);
    }

    [Fact]
    public async Task SavingTheSameVariablesAgain_ChangesNothing()
    {
        // The settings form posts the whole list every time. Counting that as a change would
        // mark every stack as out of date for pressing Save, and the redeploy prompt would
        // become something people dismiss without reading.
        var network = Given("prod");
        network.EnvironmentVariables = [new EnvironmentVariable { Name = "DB_HOST", Value = "db" }];

        await _endpoint.HandleAsync(
            new UpdateNetworkRequest
            {
                Name = "prod",
                EnvironmentVariables = [new EnvironmentVariableInput { Name = "DB_HOST", Value = "db" }]
            },
            default);

        Assert.Equal(1, network.VariablesVersion);
        Assert.False(_endpoint.Response.VariablesChanged);
    }

    [Fact]
    public async Task ChangingOnlyTheVersionSuffixes_IsNotAVariableChange()
        => await AssertUnchangedAsync(new UpdateNetworkRequest
        {
            Name = "prod",
            AllowedVersionSuffixes = ["staging"]
        });

    [Fact]
    public async Task AStackDeployedOnTheCurrentVersion_IsNotDrifted()
    {
        var network = Given("prod");
        network.VariablesVersion = 4;
        network.Stacks.Add(new CustomStack
        {
            StackName = "shop",
            DockerProjectName = "orch-prod-shop",
            DeployedNetworkVariablesVersion = 4
        });

        await _endpoint.HandleAsync(new UpdateNetworkRequest { Name = "prod" }, default);

        Assert.False(Assert.Single(_endpoint.Response.AffectedStacks).IsDrifted);
    }

    [Fact]
    public async Task AStackDeployedBeforeThisWasTracked_CountsAsDrifted()
    {
        // Null means "nobody knows". Claiming it is up to date would be a guess in the
        // direction that hides the problem.
        var network = Given("prod");
        network.Stacks.Add(new CustomStack
        {
            StackName = "shop",
            DockerProjectName = "orch-prod-shop",
            DeployedNetworkVariablesVersion = null
        });

        await _endpoint.HandleAsync(new UpdateNetworkRequest { Name = "prod" }, default);

        Assert.True(Assert.Single(_endpoint.Response.AffectedStacks).IsDrifted);
    }

    private async Task AssertUnchangedAsync(UpdateNetworkRequest request)
    {
        var network = Given("prod");
        network.EnvironmentVariables = [new EnvironmentVariable { Name = "DB_HOST", Value = "db" }];

        await _endpoint.HandleAsync(request, default);

        Assert.Equal(1, network.VariablesVersion);
        Assert.False(_endpoint.Response.VariablesChanged);
    }

    private Network Given(string name)
    {
        var network = NetworkTestData.Create(name);
        _networkRepository.GetByNameAsync(name, Arg.Any<CancellationToken>()).Returns(network);
        return network;
    }
}
