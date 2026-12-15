// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Core.Exceptions;

/// <summary>
/// Thrown when a Docker CLI or Docker Engine API operation fails.
/// <see cref="UserMessage"/> carries the real output produced by Docker and is what the
/// global exception handler returns to the client, so callers see exactly what went wrong
/// instead of a generic placeholder.
/// </summary>
public class DockerOperationException : Exception
{
    public string ProjectName { get; }

    /// <summary>Short label of the attempted operation, e.g. <c>up -d (start)</c>.</summary>
    public string Operation { get; }

    /// <summary>Raw stderr captured from the Docker CLI or the Docker Engine API error response.</summary>
    public string DockerOutput { get; }

    /// <summary>Raw stdout captured from the Docker CLI. Empty for Docker Engine API errors.</summary>
    public string Stdout { get; }

    /// <summary>Exit code of the CLI process, or <c>null</c> for Docker Engine API errors.</summary>
    public int? ExitCode { get; }

    /// <summary>The command line that was executed, or <c>null</c> for Docker Engine API errors.</summary>
    public string? Command { get; }

    /// <summary>
    /// The message handed to the client. Prefers stderr and falls back to stdout, because
    /// <c>docker compose</c> reports image pull and build detail on stdout and leaves stderr
    /// empty for some failures.
    /// </summary>
    public virtual string UserMessage => BuildUserMessage();

    public DockerOperationException(
        string projectName,
        string operation,
        string dockerOutput,
        string stdout = "",
        int? exitCode = null,
        string? command = null)
        : base($"Docker '{operation}' failed for project '{projectName}': {dockerOutput}")
    {
        ProjectName = projectName;
        Operation = operation;
        DockerOutput = dockerOutput;
        Stdout = stdout;
        ExitCode = exitCode;
        Command = command;
    }

    private string BuildUserMessage()
    {
        var output = FirstNonEmpty(DockerOutput, Stdout);

        if (string.IsNullOrWhiteSpace(output))
            return ExitCode is { } code
                ? $"Docker '{Operation}' failed with exit code {code} (no output)."
                : $"Docker '{Operation}' failed (no output).";

        return $"Docker '{Operation}' failed:\n{output}";
    }

    private static string FirstNonEmpty(params string[] candidates)
        => candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.TrimEnd() ?? string.Empty;
}
