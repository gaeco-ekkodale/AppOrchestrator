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
/// Thrown when a Docker CLI process exceeded its configured time budget and was killed.
/// </summary>
public class DockerTimeoutException(
    string projectName,
    string operation,
    TimeSpan timeout,
    string dockerOutput = "",
    string stdout = "",
    string? command = null)
    : DockerOperationException(projectName, operation, dockerOutput, stdout, exitCode: null, command)
{
    public TimeSpan Timeout { get; } = timeout;

    public override string UserMessage =>
        $"Docker '{Operation}' timed out after {Timeout.TotalMinutes:0.#} minutes and was aborted."
        + (string.IsNullOrWhiteSpace(DockerOutput) ? string.Empty : $"\n{DockerOutput.TrimEnd()}");
}
