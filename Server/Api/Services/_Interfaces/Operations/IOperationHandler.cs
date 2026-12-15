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
/// What a running operation can tell the outside world about its progress.
/// </summary>
public interface IOperationContext
{
    /// <summary>The operation being executed.</summary>
    Guid OperationId { get; }

    /// <summary>
    /// Records what the operation is doing right now. Callers poll for it, so keep it
    /// short and user-facing — this is shown as-is.
    /// </summary>
    void Report(string step);

    /// <summary>
    /// Appends a line to the operation's transcript. This is what the user watches during a
    /// deployment, and what explains a failure afterwards.
    /// </summary>
    /// <param name="stream">Which stream the line came from: <c>stdout</c> or <c>stderr</c>.</param>
    /// <param name="text">The line, without a trailing newline.</param>
    void Log(string stream, string text);

    /// <summary>Records a warning that stays with the operation, also when it succeeds.</summary>
    void Warn(string message) => Log(OperationLogLine.WarningStream, message);
}

/// <summary>
/// Executes one kind of queued command. Handlers are resolved from a fresh DI scope per
/// operation, so they may depend on scoped services.
/// </summary>
/// <typeparam name="TCommand">The command this handler executes.</typeparam>
public interface IOperationHandler<in TCommand>
    where TCommand : IOperationCommand
{
    /// <summary>
    /// Runs the command. Throwing is how failure is reported: the worker turns the exception
    /// into the same message the synchronous endpoint would have returned.
    /// </summary>
    /// <returns>The resulting stack for operations that produce one, otherwise <c>null</c>.</returns>
    Task<StackDTO?> HandleAsync(TCommand command, IOperationContext context, CancellationToken ct);
}
