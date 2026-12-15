// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;

/// <summary>
/// Runs <c>docker compose up</c> for a stack workspace and turns a non-zero exit code into a
/// <see cref="Core.Exceptions.DockerOperationException"/> that carries Docker's own output.
///
/// This exists because the same "build environment, run compose, throw on failure" block was
/// duplicated verbatim across the deployment, backup and project services — and each copy
/// discarded stdout and the exit code, which are often the only diagnostics available.
/// </summary>
public interface IComposeOperationExecutor
{
    /// <summary>
    /// Builds the process environment for the stack and runs <c>docker compose up -d</c>.
    /// </summary>
    /// <param name="workspacePath">Workspace directory holding <c>docker-compose.yml</c> and <c>.env</c>.</param>
    /// <param name="projectName">Docker Compose project name.</param>
    /// <param name="networkName">Orchestrator network whose shared variables are injected. May be empty.</param>
    /// <param name="operation">Short label used in error messages, e.g. <c>up -d (env update)</c>.</param>
    /// <param name="forceRecreate">Appends <c>--force-recreate</c>.</param>
    /// <param name="progress">Optional sink for live output lines.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="Core.Exceptions.DockerOperationException">Compose returned a non-zero exit code.</exception>
    /// <exception cref="Core.Exceptions.DockerTimeoutException">Compose exceeded its time budget.</exception>
    Task ExecuteUpAsync(
        string workspacePath,
        string projectName,
        string networkName,
        string operation,
        bool forceRecreate = false,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// The same with an explicit choice of which containers compose recreates, e.g. with new
    /// anonymous volumes.
    /// </summary>
    Task ExecuteUpAsync(
        string workspacePath,
        string projectName,
        string networkName,
        string operation,
        ComposeRecreate recreate,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Starts the stack's existing containers as they are (<c>up -d --no-recreate</c>), without
    /// asking the lifecycle hooks: a start deploys nothing new, and its containers keep the
    /// values of their last deployment.
    /// </summary>
    Task ExecuteStartAsync(string workspacePath, string projectName, string networkName, CancellationToken ct = default);
}
