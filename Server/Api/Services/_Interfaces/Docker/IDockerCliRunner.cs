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

/// <summary>Outcome of a plain Docker CLI invocation.</summary>
/// <param name="ExitCode">Process exit code; <c>0</c> means success.</param>
/// <param name="Stdout">Captured standard output.</param>
/// <param name="Stderr">Captured standard error, or the timeout notice.</param>
public record DockerCliResult(int ExitCode, string Stdout, string Stderr);

/// <summary>
/// Runs short-lived <c>docker</c> CLI commands (login, logout) and captures their output.
///
/// Exists as its own seam so credential handling can be unit tested without a Docker daemon —
/// and because these calls must report failures rather than swallow them.
/// </summary>
public interface IDockerCliRunner
{
    /// <summary>
    /// Runs the Docker CLI with the given arguments.
    /// </summary>
    /// <param name="arguments">
    /// Arguments passed individually, so no value can be misread as an extra flag.
    /// </param>
    /// <param name="stdin">Optional text written to standard input, used for <c>--password-stdin</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<DockerCliResult> RunAsync(IReadOnlyList<string> arguments, string? stdin = null, CancellationToken ct = default);
}
