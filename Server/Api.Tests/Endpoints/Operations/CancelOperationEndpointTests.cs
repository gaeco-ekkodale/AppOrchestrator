// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Endpoints.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using FastEndpoints;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Endpoints.Operations;

public class CancelOperationEndpointTests
{
    private readonly IOperationRegistry _registry = Substitute.For<IOperationRegistry>();
    private readonly FakeOpenDeployments _openDeployments = new();
    private readonly CancelOperation _endpoint;

    public CancelOperationEndpointTests()
    {
        var (transaction, _) = Deployments.Transaction(_openDeployments, new RecordingOperationContext());
        _endpoint = Factory.Create<CancelOperation>(_registry, transaction);
    }

    [Fact]
    public async Task HandleAsync_Force_EndsTheOperationAndResetsWhatItLeftOpen()
    {
        var operation = OperationTestData.Queued(OperationKind.UpdateStack, "orch-demo");
        _registry.Get(operation.Id).Returns(operation);
        _registry.ForceCancel(operation.Id).Returns(true);
        await _openDeployments.UpsertAsync(new OpenDeployment
        {
            DeploymentId = operation.Id, ProjectName = "orch-demo", OperationId = operation.Id,
            StackName = "demo", NetworkName = "prod", PreparedAt = DateTime.UtcNow
        }, default);

        await _endpoint.HandleAsync(new CancelOperationRequest { Id = operation.Id, Force = true }, default);

        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);
        _registry.Received(1).ForceCancel(operation.Id);
        Assert.Empty(_openDeployments.Rows);
    }

    [Fact]
    public async Task HandleAsync_AsksTheRegistryToStopTheOperation()
    {
        var operation = OperationTestData.Queued(OperationKind.CreateStack, "orch-demo");
        _registry.Get(operation.Id).Returns(operation);
        _registry.RequestCancel(operation.Id).Returns(true);

        await _endpoint.HandleAsync(new CancelOperationRequest { Id = operation.Id }, default);

        // 202, not 204: the handler stops when it reaches its next cancellation point, and
        // what Docker already did stays done.
        Assert.Equal(202, _endpoint.HttpContext.Response.StatusCode);
        _registry.Received(1).RequestCancel(operation.Id);
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFound_ForAnOperationThisServerNeverSaw()
    {
        var id = Guid.NewGuid();
        _registry.Get(id).Returns((OperationDTO?)null);

        await _endpoint.HandleAsync(new CancelOperationRequest { Id = id }, default);

        Assert.Equal(404, _endpoint.HttpContext.Response.StatusCode);
        _registry.DidNotReceiveWithAnyArgs().RequestCancel(default);
    }

    [Fact]
    public async Task HandleAsync_Rejects_AnOperationThatAlreadyFinished()
    {
        // Nothing left to stop, and the outcome it already has is the honest answer.
        var operation = OperationTestData.Queued(OperationKind.CreateStack, "orch-demo");
        _registry.Get(operation.Id).Returns(operation);
        _registry.RequestCancel(operation.Id).Returns(false);

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            _endpoint.HandleAsync(new CancelOperationRequest { Id = operation.Id }, default));
    }
}
