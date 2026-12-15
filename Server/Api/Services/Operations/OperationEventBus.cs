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
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <inheritdoc cref="IOperationEventBus"/>
public sealed class OperationEventBus(ILogger<OperationEventBus> logger) : IOperationEventBus
{
    /// <summary>
    /// How many past state changes are kept for reconnecting clients. A client away longer
    /// than this is told to resync rather than handed a partial replay. Output lines are not
    /// in here, so this only has to cover state changes - a few per operation.
    /// </summary>
    private const int ReplayBufferSize = 200;

    /// <summary>
    /// Per-listener buffer. Dropping the oldest keeps a slow listener from stalling the
    /// server. Sized for output lines, which is what fills it during a deployment.
    /// </summary>
    private const int SubscriberBufferSize = 1024;

    private readonly ConcurrentDictionary<Guid, Subscriber> _subscribers = new();

    /// <summary>Guards the sequence counter and the replay buffer together.</summary>
    private readonly object _replayGate = new();

    private readonly Queue<OperationEvent> _replayBuffer = new(ReplayBufferSize);
    private long _sequence;

    /// <summary>
    /// Numbers the state change, keeps it for replay, and hands it to every listener.
    /// </summary>
    public void Publish(OperationDTO operation)
    {
        OperationStateEvent published;

        lock (_replayGate)
        {
            published = new OperationStateEvent(operation) { Sequence = ++_sequence };

            _replayBuffer.Enqueue(published);
            while (_replayBuffer.Count > ReplayBufferSize)
                _replayBuffer.Dequeue();
        }

        Broadcast(published);
    }

    /// <summary>
    /// Hands one output line to every listener, unbuffered.
    ///
    /// Lines carry their own per-operation index and can be re-read from the log endpoint, so
    /// there is nothing here for a reconnecting client to replay - and keeping them out of the
    /// shared buffer is what stops one image pull from evicting every state change in it.
    /// </summary>
    public void PublishLog(OperationLogLine line, string projectName) =>
        Broadcast(new OperationLogEvent(line, projectName));

    /// <summary>
    /// Announces a change Docker made on its own, unbuffered.
    ///
    /// Not replayed either, and for a stronger reason than log lines: it says "look again",
    /// and a client that reconnects looks again regardless.
    /// </summary>
    public void PublishStackState(string projectName) =>
        Broadcast(new StackStateEvent(projectName));

    private void Broadcast(OperationEvent published)
    {
        foreach (var subscriber in _subscribers.Values)
            subscriber.Write(published);
    }

    public IOperationSubscription Subscribe(long? lastEventId)
    {
        var id = Guid.NewGuid();
        var subscriber = new Subscriber(id, SubscriberBufferSize, () => Unsubscribe(id));

        // Taking the backlog and registering under the same lock is what makes the replay
        // gapless: an event published in between would otherwise land in neither.
        lock (_replayGate)
        {
            var (backlog, complete) = BuildBacklog(lastEventId);
            subscriber.SetBacklog(backlog, complete);
            _subscribers[id] = subscriber;
        }

        logger.LogDebug("Operation stream listener {SubscriberId} connected.", id);
        return subscriber;
    }

    /// <summary>
    /// Collects everything published after the client's last known event.
    /// </summary>
    private (IReadOnlyList<OperationEvent> Backlog, bool Complete) BuildBacklog(long? lastEventId)
    {
        if (lastEventId is not { } lastSeen)
            return ([], true);

        if (_replayBuffer.Count == 0)
        {
            // Nothing buffered. Only a client that is already up to date can be sure it
            // missed nothing; anything else may have gaps the buffer no longer covers.
            return ([], lastSeen >= _sequence);
        }

        var oldestRetained = _replayBuffer.Peek().Sequence ?? 0;
        var complete = lastSeen >= oldestRetained - 1;

        return (_replayBuffer.Where(e => e.Sequence > lastSeen).ToList(), complete);

    }

    private void Unsubscribe(Guid id)
    {
        if (_subscribers.TryRemove(id, out var subscriber))
        {
            subscriber.Complete();
            logger.LogDebug("Operation stream listener {SubscriberId} disconnected.", id);
        }
    }

    private sealed class Subscriber(Guid id, int bufferSize, Action onDispose) : IOperationSubscription
    {
        private readonly Channel<OperationEvent> _channel =
            Channel.CreateBounded<OperationEvent>(new BoundedChannelOptions(bufferSize)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });

        private int _disposed;

        public IReadOnlyList<OperationEvent> Backlog { get; private set; } = [];

        public bool BacklogComplete { get; private set; } = true;

        public Guid Id => id;

        public void SetBacklog(IReadOnlyList<OperationEvent> backlog, bool complete)
        {
            Backlog = backlog;
            BacklogComplete = complete;
        }

        public void Write(OperationEvent published) => _channel.Writer.TryWrite(published);

        public void Complete() => _channel.Writer.TryComplete();

        public IAsyncEnumerable<OperationEvent> ReadAllAsync(CancellationToken ct) =>
            _channel.Reader.ReadAllAsync(ct);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                onDispose();
        }
    }
}
