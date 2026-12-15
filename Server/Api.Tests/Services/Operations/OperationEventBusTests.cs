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

public class OperationEventBusTests
{
    private readonly OperationEventBus _bus = new(Substitute.For<ILogger<OperationEventBus>>());

    [Fact]
    public async Task ALiveListener_ReceivesWhatIsPublished()
    {
        using var subscription = _bus.Subscribe(null);

        _bus.Publish(Operation("my-stack", OperationState.Running));

        var published = await FirstStateAsync(subscription);

        Assert.Equal("my-stack", published.Operation.ProjectName);
        Assert.Equal(1, published.Sequence);
    }

    [Fact]
    public void AFreshListener_GetsNoBacklog()
    {
        _bus.Publish(Operation("my-stack", OperationState.Running));

        using var subscription = _bus.Subscribe(null);

        Assert.Empty(subscription.Backlog);
        Assert.True(subscription.BacklogComplete);
    }

    [Fact]
    public void AReconnectingListener_ReplaysOnlyWhatItMissed()
    {
        _bus.Publish(Operation("stack-a", OperationState.Queued));
        _bus.Publish(Operation("stack-b", OperationState.Running));
        _bus.Publish(Operation("stack-c", OperationState.Succeeded));

        using var subscription = _bus.Subscribe(lastEventId: 1);

        Assert.True(subscription.BacklogComplete);
        Assert.Equal(
            ["stack-b", "stack-c"],
            subscription.Backlog.OfType<OperationStateEvent>().Select(e => e.Operation.ProjectName));
    }

    [Fact]
    public void AListenerThatIsUpToDate_ReplaysNothing()
    {
        _bus.Publish(Operation("my-stack", OperationState.Succeeded));

        using var subscription = _bus.Subscribe(lastEventId: 1);

        Assert.Empty(subscription.Backlog);
        Assert.True(subscription.BacklogComplete);
    }

    [Fact]
    public void AListenerAwayLongerThanTheBuffer_IsToldToResync()
    {
        // Replaying part of what it missed would leave the client silently out of date; saying
        // so lets it reload the real state instead.
        for (var i = 0; i < 2100; i++)
            _bus.Publish(Operation($"stack-{i}", OperationState.Succeeded));

        using var subscription = _bus.Subscribe(lastEventId: 1);

        Assert.False(subscription.BacklogComplete);
    }

    [Fact]
    public async Task EveryListener_SeesEveryEvent()
    {
        using var first = _bus.Subscribe(null);
        using var second = _bus.Subscribe(null);

        _bus.Publish(Operation("my-stack", OperationState.Running));

        Assert.Equal("my-stack", (await FirstStateAsync(first)).Operation.ProjectName);
        Assert.Equal("my-stack", (await FirstStateAsync(second)).Operation.ProjectName);
    }

    [Fact]
    public async Task ADisposedListener_StopsReceiving_AndEndsItsStream()
    {
        var subscription = _bus.Subscribe(null);

        subscription.Dispose();
        _bus.Publish(Operation("my-stack", OperationState.Running));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var received = new List<OperationEvent>();

        await foreach (var published in subscription.ReadAllAsync(timeout.Token))
            received.Add(published);

        Assert.Empty(received);
    }

    [Fact]
    public void Sequences_AreMonotonic()
    {
        using var subscription = _bus.Subscribe(null);

        _bus.Publish(Operation("stack-a", OperationState.Queued));
        _bus.Publish(Operation("stack-b", OperationState.Queued));

        using var replay = _bus.Subscribe(lastEventId: 0);
        Assert.Equal([1, 2], replay.Backlog.Select(e => e.Sequence));
    }

    [Fact]
    public async Task LogLines_ReachListeners_AsTheirOwnEvents()
    {
        using var subscription = _bus.Subscribe(null);

        _bus.PublishLog(
            new OperationLogLine { Index = 0, Stream = "stderr", Text = "pull access denied" },
            "my-stack");

        var published = Assert.IsType<OperationLogEvent>(await FirstAsync(subscription));

        Assert.Equal("pull access denied", published.Line.Text);
        Assert.Equal("stderr", published.Line.Stream);

        // The project travels on the event so a stream filtered to one stack can drop foreign
        // lines without looking each one up.
        Assert.Equal("my-stack", published.ProjectName);
    }

    [Fact]
    public void OnlyStateChanges_AreReplayed()
    {
        // Output is deliberately not in the replay buffer: it is numbered per operation and
        // re-read from the log endpoint, so one noisy image pull cannot push every state
        // change out of a buffer a reconnecting client depends on.
        _bus.Publish(Operation("my-stack", OperationState.Running));
        _bus.PublishLog(new OperationLogLine { Index = 0, Text = "pulling" }, "my-stack");
        _bus.Publish(Operation("my-stack", OperationState.Failed));

        using var replay = _bus.Subscribe(lastEventId: 0);

        Assert.Collection(
            replay.Backlog,
            e => Assert.IsType<OperationStateEvent>(e),
            e => Assert.IsType<OperationStateEvent>(e));
        Assert.Equal(new long?[] { 1, 2 }, replay.Backlog.Select(e => e.Sequence));
    }

    [Fact]
    public void ALogLine_CarriesNoReplaySequence()
    {
        // Which is what tells the stream endpoint not to give it an SSE id: resuming from a
        // log line's id would ask the buffer for something it never held.
        using var subscription = _bus.Subscribe(lastEventId: null);

        _bus.PublishLog(new OperationLogLine { Index = 0, Text = "pulling" }, "my-stack");

        var published = FirstAsync(subscription).GetAwaiter().GetResult();
        Assert.Null(published.Sequence);
    }

    [Fact]
    public async Task AStackStateEvent_CarriesTheProject_AndNoOperation()
    {
        // Docker changed something on its own: there is no operation behind it, which is also
        // what keeps it out of a stream narrowed to one.
        using var subscription = _bus.Subscribe(lastEventId: null);

        _bus.PublishStackState("my-stack");

        var published = Assert.IsType<StackStateEvent>(await FirstAsync(subscription));
        Assert.Equal("my-stack", published.ProjectName);
        Assert.Null(published.OperationId);
        Assert.Null(published.Sequence);
    }

    private static async Task<OperationStateEvent> FirstStateAsync(IOperationSubscription subscription) =>
        Assert.IsType<OperationStateEvent>(await FirstAsync(subscription));

    private static async Task<OperationEvent> FirstAsync(IOperationSubscription subscription)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await foreach (var published in subscription.ReadAllAsync(timeout.Token))
            return published;

        throw new TimeoutException("No event arrived.");
    }

    private static OperationDTO Operation(string projectName, OperationState state) => new()
    {
        Id = Guid.NewGuid(),
        Kind = OperationKind.StartStack,
        State = state,
        ProjectName = projectName,
        EnqueuedAt = DateTime.UtcNow
    };
}
