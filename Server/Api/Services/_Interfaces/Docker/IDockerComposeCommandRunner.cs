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
/// A single line of output produced by a running <c>docker compose</c> process.
/// </summary>
/// <param name="Stream">Either <c>stdout</c> or <c>stderr</c>.</param>
/// <param name="Text">The line content, without the trailing newline.</param>
public record ComposeOutputLine(string Stream, string Text);

/// <summary>
/// Represents the outcome of a single <c>docker compose</c> CLI invocation.
/// </summary>
/// <param name="ExitCode">
/// Process exit code. A value of <c>0</c> indicates success; any other value indicates failure.
/// </param>
/// <param name="Stdout">
/// Captured standard output of the process. Carries image pull and build detail, which is the
/// only useful diagnostic for some failures where stderr stays empty.
/// </param>
/// <param name="Stderr">
/// Captured standard error of the process. Typically contains Docker Engine log output and
/// error messages when the exit code is non-zero.
/// </param>
/// <param name="Command">The command line that was executed, for diagnostics.</param>
public record DockerComposeCommandResult(int ExitCode, string Stdout, string Stderr, string Command);

/// <summary>Which existing containers <c>docker compose up</c> recreates.</summary>
public enum ComposeRecreate
{
    /// <summary>Those whose configuration changed (compose's default).</summary>
    WhenChanged,

    /// <summary>All of them: <c>--force-recreate</c>.</summary>
    Always,

    /// <summary>None; existing containers are only started: <c>--no-recreate</c>.</summary>
    Never,

    /// <summary>
    /// All of them, with new anonymous volumes instead of those of the previous containers:
    /// <c>--force-recreate --renew-anon-volumes</c>. The old volumes stay until pruned.
    /// </summary>
    WithNewAnonymousVolumes
}

/// <summary>
/// Executes <c>docker compose up -d --remove-orphans</c> in a controlled subprocess with
/// a caller-supplied process environment dictionary and structured per-line logging.
///
/// Centralising CLI invocation here keeps Docker compose process-spawning specifics out of
/// higher-level services and makes the command runner independently mockable in tests.
/// The environment dictionary is built by <see cref="IComposeEnvironmentBuilder"/>.
/// </summary>
public interface IDockerComposeCommandRunner
{
    /// <summary>
    /// Runs <c>docker compose up -d --remove-orphans</c> inside the given working directory for
    /// the specified Compose project name.
    /// </summary>
    /// <param name="workingDirectory">
    /// Absolute path to the workspace directory that contains <c>docker-compose.yml</c>
    /// and <c>.env</c>. This becomes the working directory for the spawned process so that
    /// Docker Compose can locate its configuration files.
    /// </param>
    /// <param name="projectName">
    /// Docker Compose project name passed via <c>-p &lt;projectName&gt;</c>.
    /// </param>
    /// <param name="environment">
    /// Complete set of extra process environment variables to inject into the compose process.
    /// Built by <see cref="IComposeEnvironmentBuilder.BuildAsync"/> which includes system,
    /// per-stack, and shared network-level variables.
    /// </param>
    /// <param name="recreate">Which existing containers to recreate.</param>
    /// <param name="composeFiles">
    /// Compose files passed with <c>-f</c>, in order; <c>null</c> lets compose find
    /// <c>docker-compose.yml</c> itself.
    /// </param>
    /// <param name="timeout">
    /// Time budget for the process. Defaults to <c>Orchestrator:ComposeCommandTimeout</c>.
    /// </param>
    /// <param name="progress">
    /// Optional sink receiving each output line as it is produced, for live progress reporting.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// A <see cref="DockerComposeCommandResult"/> with the exit code and captured output streams.
    /// The caller is responsible for inspecting <see cref="DockerComposeCommandResult.ExitCode"/>
    /// and reacting to non-zero values.
    /// </returns>
    /// <exception cref="Core.Exceptions.DockerTimeoutException">
    /// The process exceeded <paramref name="timeout"/> and its process tree was killed.
    /// </exception>
    Task<DockerComposeCommandResult> RunComposeUpAsync(
        string workingDirectory,
        string projectName,
        Dictionary<string, string> environment,
        ComposeRecreate recreate = ComposeRecreate.WhenChanged,
        IReadOnlyList<string>? composeFiles = null,
        TimeSpan? timeout = null,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Runs <c>docker compose config --format json</c>: the compose file with every variable
    /// resolved. The output holds the stack's values, so it is neither logged nor reported.
    /// </summary>
    Task<DockerComposeCommandResult> RunComposeConfigAsync(
        string workingDirectory,
        string projectName,
        Dictionary<string, string> environment,
        CancellationToken ct = default);
}
