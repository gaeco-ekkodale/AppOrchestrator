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
/// The one way an endpoint hands work to the background queue: claim the project, queue the
/// command, and release the claim again if queueing fails.
/// </summary>
public interface IOperationLauncher
{
    /// <summary>
    /// Accepts the command for background execution.
    /// </summary>
    /// <param name="kind">What the operation does; shown to the user.</param>
    /// <param name="projectName">Docker Compose project the operation acts on.</param>
    /// <param name="stackName">Display name of the stack, when the endpoint knows it.</param>
    /// <param name="command">The payload a handler will execute.</param>
    /// <param name="ct">Request token; only used to abort queueing, never the operation itself.</param>
    /// <returns>The accepted operation, already in <see cref="OperationState.Queued"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when another operation is already running for the same project. Surfaces as
    /// 409, so the caller learns immediately instead of waiting behind an invisible queue.
    /// </exception>
    Task<OperationDTO> LaunchAsync(
        OperationKind kind,
        string projectName,
        string? stackName,
        IOperationCommand command,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? alsoClaims = null);
}
