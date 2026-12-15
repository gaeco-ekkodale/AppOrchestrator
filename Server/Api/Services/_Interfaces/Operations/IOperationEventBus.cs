// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

/// <summary>
/// Something that happened to an operation.
/// </summary>
/// <param name="OperationId">
/// The operation the event belongs to, or <c>null</c> for something that happened without one
/// — a container Docker changed on its own.
/// </param>
/// <param name="ProjectName">
/// The stack the event belongs to, carried on the event so a filtered stream can drop foreign
/// events without a registry lookup per event - and without repeating the name on the wire.
/// </param>
public abstract record OperationEvent(Guid? OperationId, string ProjectName)
{
    /// <summary>
    /// Replay number, monotonic within a server process and reset on restart.
    ///
    /// Only state changes carry one: they are the events a reconnecting client has to be
    /// handed again, and they are few. Output lines are numbered per operation instead and
    /// recovered from the log endpoint by index, so a noisy image pull cannot push the state
    /// changes out of the replay buffer.
    /// </summary>
    public long? Sequence { get; init; }
}

/// <summary>The operation changed state.</summary>
/// <param name="Operation">The operation as it looked after the change.</param>
public sealed record OperationStateEvent(OperationDTO Operation)
    : OperationEvent(Operation.Id, Operation.ProjectName);

/// <summary>The operation produced a line of output.</summary>
public sealed record OperationLogEvent(OperationLogLine Line, string ProjectName)
    : OperationEvent(Line.OperationId, ProjectName);

/// <summary>
/// Docker changed something about the stack's containers.
///
/// Carries no state: reading it here would race the next event, and the client refetches
/// anyway - what it gets back is current by definition.
/// </summary>
public sealed record StackStateEvent(string ProjectName)
    : OperationEvent(null, ProjectName);

/// <summary>
/// One connected listener. Disposing it unsubscribes.
/// </summary>
public interface IOperationSubscription : IDisposable
{
    /// <summary>
    /// Events the client missed while it was away, oldest first. Empty for a fresh connection.
    /// </summary>
    IReadOnlyList<OperationEvent> Backlog { get; }

    /// <summary>
    /// <c>false</c> when the client has been away longer than the buffer reaches, so the
    /// backlog cannot be completed. The client then needs a full snapshot instead of a replay.
    /// </summary>
    bool BacklogComplete { get; }

    /// <summary>Yields events as they happen, until the connection is closed.</summary>
    IAsyncEnumerable<OperationEvent> ReadAllAsync(CancellationToken ct);
}

/// <summary>
/// Fans operation state changes and output lines out to connected listeners.
/// </summary>
public interface IOperationEventBus
{
    /// <summary>Publishes the operation's current state to every listener.</summary>
    void Publish(OperationDTO operation);

    /// <summary>Publishes one line of operation output to every listener.</summary>
    /// <param name="line">The captured line.</param>
    /// <param name="projectName">The stack the line belongs to, used for stream filtering.</param>
    void PublishLog(OperationLogLine line, string projectName);

    /// <summary>
    /// Tells every listener that the stack's containers changed, without saying how.
    /// </summary>
    void PublishStackState(string projectName);

    /// <summary>
    /// Starts listening.
    /// </summary>
    /// <param name="lastEventId">
    /// The highest sequence the client already saw, from its <c>Last-Event-ID</c> header;
    /// <c>null</c> for a fresh connection.
    /// </param>
    IOperationSubscription Subscribe(long? lastEventId);
}
