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

public class OperationLauncherTests
{
    private readonly OperationRegistry _registry = new(new OperationEventBus(Substitute.For<ILogger<OperationEventBus>>()),
            Substitute.For<IOperationJournal>(),
            Substitute.For<ILogger<OperationRegistry>>());
    private readonly IOperationQueue _queue = Substitute.For<IOperationQueue>();
    private readonly OperationLauncher _launcher;

    public OperationLauncherTests()
    {
        _launcher = new OperationLauncher(_registry, _queue, Substitute.For<ICurrentActor>(), Substitute.For<ILogger<OperationLauncher>>());
    }

    [Fact]
    public async Task LaunchAsync_QueuesTheCommand_UnderTheAcceptedOperation()
    {
        var command = new StartStackCommand("my-stack");

        var operation = await _launcher.LaunchAsync(OperationKind.StartStack, "my-stack", "My Stack", command);

        Assert.Equal(OperationState.Queued, operation.State);
        Assert.Equal("My Stack", operation.StackName);
        await _queue.Received(1).EnqueueAsync(
            Arg.Is<OperationEnvelope>(e => e.OperationId == operation.Id && e.Command == command),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LaunchAsync_Refuses_WhileTheStackIsBusy()
    {
        await _launcher.LaunchAsync(OperationKind.StartStack, "my-stack", null, new StartStackCommand("my-stack"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _launcher.LaunchAsync(OperationKind.StopStack, "my-stack", null, new StopStackCommand("my-stack")));

        // The message names the operation in the way, so the caller can watch it instead of retrying blindly.
        Assert.Contains("my-stack", ex.Message);
        Assert.Contains("StartStack", ex.Message);
    }

    [Fact]
    public async Task LaunchAsync_ReleasesTheStack_WhenQueueingFails()
    {
        // Otherwise the stack stays claimed by an operation that will never run, and every
        // later request is refused until the server restarts.
        _queue.EnqueueAsync(Arg.Any<OperationEnvelope>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new InvalidOperationException("queue is gone"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _launcher.LaunchAsync(OperationKind.StartStack, "my-stack", null, new StartStackCommand("my-stack")));

        Assert.Null(_registry.GetActiveForProject("my-stack"));
    }
}
