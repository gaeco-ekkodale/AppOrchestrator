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
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Docker.DotNet;
using System.Net;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Docker;

public class DockerCallGuardTests
{
    [Fact]
    public async Task ExecuteAsync_TranslatesMissingContainer_ToResourceNotFound()
    {
        await Assert.ThrowsAsync<DockerResourceNotFoundException>(() =>
            DockerCallGuard.ExecuteAsync("orch-demo", "start container",
                () => throw new DockerContainerNotFoundException(HttpStatusCode.NotFound, "no such container")));
    }

    [Fact]
    public async Task ExecuteAsync_KeepsDockerWording_ForApiErrors()
    {
        var ex = await Assert.ThrowsAsync<DockerOperationException>(() =>
            DockerCallGuard.ExecuteAsync("orch-demo", "start container",
                () => throw new DockerApiException(
                    HttpStatusCode.InternalServerError,
                    """{"message":"driver failed programming external connectivity"}""")));

        Assert.Contains("driver failed programming external connectivity", ex.UserMessage, StringComparison.Ordinal);
        // The raw JSON envelope must not leak into the user-facing message.
        Assert.DoesNotContain("{\"message\"", ex.UserMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteAsync_TreatsTransportFailures_AsDaemonUnavailable()
    {
        await Assert.ThrowsAsync<DockerUnavailableException>(() =>
            DockerCallGuard.ExecuteAsync("orch-demo", "list containers",
                () => throw new HttpRequestException("connection refused")));
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsValue_WhenCallSucceeds()
    {
        var result = await DockerCallGuard.ExecuteAsync("orch-demo", "list containers", () => Task.FromResult(42));

        Assert.Equal(42, result);
    }
}
