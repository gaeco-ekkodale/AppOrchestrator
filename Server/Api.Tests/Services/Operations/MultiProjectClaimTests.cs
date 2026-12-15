// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Operations;

/// <summary>An operation on a whole environment holds every stack it touches, all or nothing.</summary>
public class MultiProjectClaimTests
{
    private readonly OperationRegistry _registry = new(
        new OperationEventBus(Substitute.For<ILogger<OperationEventBus>>()),
        Substitute.For<IOperationJournal>(),
        Substitute.For<ILogger<OperationRegistry>>());

    [Fact]
    public void AnEnvironmentOperation_LocksEveryStack_UntilItFinishes()
    {
        var env = _registry.Reserve(OperationKind.BackupEnvironment, "environment-prod", null, alsoClaims: ["a", "b"]).Operation!;

        Assert.False(_registry.Reserve(OperationKind.StartStack, "a", null).Succeeded);
        Assert.False(_registry.Reserve(OperationKind.StartStack, "b", null).Succeeded);
        Assert.Equal(env.Id, _registry.GetLatestForProject("b")!.Id);

        _registry.MarkSucceeded(env.Id, null);

        Assert.True(_registry.Reserve(OperationKind.StartStack, "a", null).Succeeded);
        Assert.True(_registry.Reserve(OperationKind.StartStack, "b", null).Succeeded);
    }

    [Fact]
    public void WhenOneStackIsBusy_NothingIsLocked()
    {
        var busy = _registry.Reserve(OperationKind.UpdateStack, "b", null).Operation!;

        var refused = _registry.Reserve(OperationKind.BackupEnvironment, "environment-prod", null, alsoClaims: ["a", "b"]);

        Assert.False(refused.Succeeded);
        Assert.Equal(busy.Id, refused.ConflictingOperationId);
        Assert.True(_registry.Reserve(OperationKind.StartStack, "a", null).Succeeded);
        Assert.True(_registry.Reserve(OperationKind.StartStack, "environment-prod", null).Succeeded);
    }
}
