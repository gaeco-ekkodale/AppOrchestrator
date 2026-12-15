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
/// Result of asking to run an operation on a project.
/// </summary>
/// <param name="Operation">The accepted operation, or <c>null</c> when the project is busy.</param>
/// <param name="ConflictingOperationId">The operation already running on that project.</param>
public readonly record struct OperationReservation(OperationDTO? Operation, Guid? ConflictingOperationId)
{
    /// <summary>Whether the caller may enqueue.</summary>
    public bool Succeeded => Operation is not null;
}

/// <summary>
/// Tracks every operation the server currently knows about, and enforces that at most one
/// runs per Docker Compose project.
///
/// Deliberately in memory: a persisted <c>Installing</c> would survive a restart that killed
/// the work it described, and nothing would ever clean it up. Losing the record on restart is
/// the honest outcome — the live Docker state still tells the truth.
/// </summary>
public interface IOperationRegistry
{
    /// <summary>
    /// Identifies this server process. Changes on every restart.
    /// </summary>
    Guid ServerInstanceId { get; }

    /// <summary>
    /// Claims the project and registers a queued operation, or reports which operation
    /// already holds it. The claim is atomic, so two concurrent requests cannot both win.
    /// </summary>
    /// <param name="alsoClaims">
    /// Further projects the operation needs to itself, e.g. every stack of an environment.
    /// Either all are claimed or none.
    /// </param>
    OperationReservation Reserve(
        OperationKind kind, string projectName, string? stackName, string? requestedBy = null,
        IReadOnlyCollection<string>? alsoClaims = null);

    /// <summary>Releases a reservation whose work was never queued.</summary>
    void Abandon(Guid id);

    /// <summary>Returns the operation, or <c>null</c> when this server has no record of it.</summary>
    OperationDTO? Get(Guid id);

    /// <summary>Returns every tracked operation, newest first.</summary>
    IReadOnlyList<OperationDTO> GetAll();

    /// <summary>Returns the operation currently holding the project, if any.</summary>
    OperationDTO? GetActiveForProject(string projectName);

    /// <summary>
    /// Returns the most recent operation for the project, running or finished.
    ///
    /// One lookup serves both questions the stack view asks: while an operation runs it is the
    /// newest one, and once it ends it is the one whose outcome still needs showing. That is
    /// what lets a stack whose first deployment failed say so instead of looking merely empty.
    /// </summary>
    OperationDTO? GetLatestForProject(string projectName);

    /// <summary>
    /// The same answer as <see cref="GetLatestForProject"/>, for every project at once.
    ///
    /// The stack list needs one per stack and is polled while anything is in motion, so asking
    /// per project made it scan every tracked operation once per stack.
    /// </summary>
    IReadOnlyDictionary<string, OperationDTO> GetLatestByProject();

    /// <summary>Marks the operation as picked up by a worker.</summary>
    void MarkRunning(Guid id);

    /// <summary>Records what the operation is doing right now.</summary>
    void Report(Guid id, string step);

    /// <summary>
    /// Appends a line of output to the operation's transcript and publishes it to listeners.
    /// </summary>
    /// <param name="id">The operation.</param>
    /// <param name="stream">Which stream the line came from: <c>stdout</c> or <c>stderr</c>.</param>
    /// <param name="text">The line, without a trailing newline.</param>
    void AppendLog(Guid id, string stream, string text);

    /// <summary>
    /// Returns the transcript recorded so far.
    /// </summary>
    /// <param name="id">The operation.</param>
    /// <param name="afterIndex">
    /// Return only lines after this index. Pass <c>-1</c> for the whole transcript. Lets a
    /// client that watched part of the stream fetch the rest without duplicating what it has.
    /// </param>
    IReadOnlyList<OperationLogLine> GetLog(Guid id, int afterIndex = -1);

    /// <summary>Completes the operation and frees its project.</summary>
    void MarkSucceeded(Guid id, StackDTO? result);

    /// <summary>Fails the operation with a user-facing message and frees its project.</summary>
    void MarkFailed(Guid id, string error);

    /// <summary>Marks the operation as aborted and frees its project.</summary>
    void MarkCanceled(Guid id);

    /// <summary>
    /// Asks a queued or running operation to stop.
    ///
    /// A request, not an order: the handler notices at its next cancellation point, and a
    /// compose run in progress is killed with its process tree. The operation reaches
    /// <see cref="OperationState.Canceled"/> when the worker gets there, not here.
    /// </summary>
    /// <returns><c>false</c> if the operation is unknown or has already finished.</returns>
    /// <remarks>A queued operation ends right away, so a worker that is busy elsewhere does not keep it.</remarks>
    bool RequestCancel(Guid id);

    /// <summary>
    /// Ends an operation that does not react to <see cref="RequestCancel"/> and frees its stacks.
    /// Its handler may still be running; whatever it does from now on is no longer reported.
    /// </summary>
    /// <returns><c>false</c> if the operation is unknown or has already finished.</returns>
    bool ForceCancel(Guid id);

    /// <summary>
    /// A token cancelled when this operation is asked to stop. <see cref="CancellationToken.None"/>
    /// for an operation that is already finished or unknown.
    /// </summary>
    CancellationToken GetCancellationToken(Guid id);

    /// <summary>Drops finished operations that are past their retention, oldest first.</summary>
    void Prune(DateTime utcNow);

    /// <summary>
    /// Takes over an operation a previous server process left unfinished. It counts as
    /// <see cref="OperationState.Interrupted"/> and holds its project until released.
    /// </summary>
    void RestoreInterrupted(OperationDTO operation, IReadOnlyList<OperationLogLine> log);

    /// <summary>Frees the project of an interrupted operation after an operator has checked it.</summary>
    ReleaseResult ReleaseInterrupted(Guid id);
}

/// <summary>Outcome of <see cref="IOperationRegistry.ReleaseInterrupted"/>.</summary>
public enum ReleaseResult
{
    Released,
    NotFound,
    NotInterrupted
}
