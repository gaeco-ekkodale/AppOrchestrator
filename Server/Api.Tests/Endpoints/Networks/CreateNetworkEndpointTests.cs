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
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using Gaeco.AppOrchestrator.Api.Services;
using Microsoft.AspNetCore.DataProtection;
using Gaeco.AppOrchestrator.Abstractions.Environments;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Networks;

public class CreateNetworkEndpointTests
{
    private readonly INetworkRepository _networkRepository;
    private readonly IDockerNetworkService _dockerNetworkService;
    private readonly CreateNetwork _endpoint;
    private readonly IEnvironmentLifecycleHook _hook = Substitute.For<IEnvironmentLifecycleHook>();
    private readonly EnvironmentNotices _notices = new();

    [Fact]
    public async Task HandleAsync_AFailingEnvironmentHook_LeavesTheEnvironment_AndShowsANotice()
    {
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Network?)null);
        _hook.Name.Returns("platform-client-scope");
        _hook.OnEnvironmentCreatedAsync("prod", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("missing manage-clients")));

        await _endpoint.HandleAsync(new CreateNetworkRequest { Name = "prod" }, CancellationToken.None);

        Assert.Equal(201, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal("missing manage-clients", Assert.Single(_notices.For("prod")).Message);
        Assert.Equal("platform-client-scope", Assert.Single(_endpoint.Response.Notices).Source);
    }

    public CreateNetworkEndpointTests()
    {
        _networkRepository = Substitute.For<INetworkRepository>();
        _dockerNetworkService = Substitute.For<IDockerNetworkService>();
        _endpoint = FastEndpoints.Factory.Create<CreateNetwork>(
            _networkRepository, _dockerNetworkService, new ValueProtector(new EphemeralDataProtectionProvider()),
            new[] { _hook }, _notices, Substitute.For<Microsoft.Extensions.Logging.ILogger<CreateNetwork>>());
        NetworkEndpointTestHelper.InitializeNetworkMapper(_endpoint);
    }

    [Fact]
    public async Task HandleAsync_ReturnsCreated_WhenNetworkDoesNotExist()
    {
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Network?)null);

        await _endpoint.HandleAsync(new CreateNetworkRequest { Name = "prod" }, TestContext.Current.CancellationToken);

        Assert.Equal(201, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal("prod", _endpoint.Response.Name);
    }

    [Fact]
    public async Task HandleAsync_ThrowsValidationFailure_WhenNetworkAlreadyExists()
    {
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns(NetworkTestData.Create("prod"));

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(new CreateNetworkRequest { Name = "prod" }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandleAsync_PropagatesException_WhenDockerCreateFails()
    {
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Network?)null);

        _dockerNetworkService.CreateNetworkAsync("prod", Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("docker failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _endpoint.HandleAsync(new CreateNetworkRequest { Name = "prod" }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Validator_RejectsNameWithInvalidCharacters()
    {
        var validator = new CreateNetworkRequestValidator();
        var result = validator.Validate(new CreateNetworkRequest { Name = "name with spaces" });

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task HandleAsync_PersistsAllowedVersionSuffixes_WhenProvided()
    {
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Network?)null);

        await _endpoint.HandleAsync(new CreateNetworkRequest
        {
            Name = "prod",
            AllowedVersionSuffixes = ["beta", "rc"]
        }, TestContext.Current.CancellationToken);

        Assert.Equal(201, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal(["beta", "rc"], _endpoint.Response.AllowedVersionSuffixes);
    }

    [Fact]
    public async Task HandleAsync_DeduplicatesSuffixes_WhenDuplicatesProvided()
    {
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns((Gaeco.AppOrchestrator.Domain.Models.Network?)null);

        await _endpoint.HandleAsync(new CreateNetworkRequest
        {
            Name = "prod",
            AllowedVersionSuffixes = ["beta", "BETA", "rc"]
        }, TestContext.Current.CancellationToken);

        Assert.Equal(201, _endpoint.HttpContext.Response.StatusCode);
        Assert.Equal(2, _endpoint.Response.AllowedVersionSuffixes?.Count);
    }
}
