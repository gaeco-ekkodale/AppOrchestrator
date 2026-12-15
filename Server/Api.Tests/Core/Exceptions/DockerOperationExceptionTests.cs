// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Exceptions;

namespace Gaeco.AppOrchestrator.Api.Tests.Core.Exceptions;

public class DockerOperationExceptionTests
{
    [Fact]
    public void UserMessage_ContainsDockerStderr()
    {
        var sut = new DockerOperationException(
            "orch-demo", "up -d", "Error response from daemon: port is already allocated");

        Assert.Contains("port is already allocated", sut.UserMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void UserMessage_FallsBackToStdout_WhenStderrIsEmpty()
    {
        // Compose reports image pull and build detail on stdout, and leaves stderr empty
        // for some failures — without the fallback the user would get no reason at all.
        var sut = new DockerOperationException(
            "orch-demo", "up -d", dockerOutput: "   ", stdout: "failed to pull image nginx:nope");

        Assert.Contains("failed to pull image nginx:nope", sut.UserMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void UserMessage_ReportsExitCode_WhenDockerSaidNothing()
    {
        var sut = new DockerOperationException(
            "orch-demo", "up -d", dockerOutput: "", stdout: "", exitCode: 17);

        Assert.Contains("17", sut.UserMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Timeout_ReportsTheBudgetThatWasExceeded()
    {
        var sut = new DockerTimeoutException(
            "orch-demo", "up -d", TimeSpan.FromMinutes(10), "pulling...");

        Assert.Contains("10", sut.UserMessage, StringComparison.Ordinal);
        Assert.Contains("timed out", sut.UserMessage, StringComparison.Ordinal);
    }
}
