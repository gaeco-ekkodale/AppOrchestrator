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
using Gaeco.AppOrchestrator.Api.Core.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NSubstitute;
using System.Text.Json;

namespace Gaeco.AppOrchestrator.Api.Tests.Core.Middleware;

public class ExceptionHandlingMiddlewareTests
{
    [Fact]
    public async Task DockerFailure_ReturnsDockerOutputAsTheErrorText()
    {
        var (status, error) = await InvokeAsync(new DockerOperationException(
            "orch-demo", "up -d", "Error response from daemon: port is already allocated"));

        Assert.Equal(502, status);
        Assert.Contains("port is already allocated", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DockerTimeout_ReturnsGatewayTimeout()
    {
        var (status, _) = await InvokeAsync(
            new DockerTimeoutException("orch-demo", "up -d", TimeSpan.FromMinutes(10)));

        Assert.Equal(504, status);
    }

    [Fact]
    public async Task MissingDockerResource_ReturnsNotFound()
    {
        var (status, error) = await InvokeAsync(new DockerResourceNotFoundException("no such container"));

        Assert.Equal(404, status);
        Assert.Equal("no such container", error);
    }

    [Fact]
    public async Task UnreachableDaemon_ReturnsServiceUnavailable()
    {
        var (status, _) = await InvokeAsync(new DockerUnavailableException("connection refused"));

        Assert.Equal(503, status);
    }

    [Fact]
    public async Task HostPathFailure_ReturnsServerError_NotConflict()
    {
        // It used to derive from InvalidOperationException and surfaced as 409, which told the
        // operator nothing about the actual mount misconfiguration.
        var (status, _) = await InvokeAsync(new HostPathResolutionException("no bind-mount covers /orchestrator"));

        Assert.Equal(500, status);
    }

    [Fact]
    public async Task UnknownFailure_StaysGeneric()
    {
        var (status, error) = await InvokeAsync(new Exception("internal detail that must not leak"));

        Assert.Equal(500, status);
        Assert.DoesNotContain("internal detail", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AbortedRequest_WritesNothing()
    {
        var context = new DefaultHttpContext();
        using var body = new MemoryStream();
        context.Response.Body = body;

        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        context.RequestAborted = aborted.Token;

        var sut = new ExceptionHandlingMiddleware(
            _ => throw new OperationCanceledException(),
            Substitute.For<ILogger<ExceptionHandlingMiddleware>>());

        await sut.InvokeAsync(context);

        Assert.Equal(0, body.Length);
    }

    /// <summary>Runs the middleware over a pipeline that throws, and reads back the JSON body.</summary>
    private static async Task<(int Status, string Error)> InvokeAsync(Exception thrown)
    {
        var context = new DefaultHttpContext();
        using var body = new MemoryStream();
        context.Response.Body = body;

        var sut = new ExceptionHandlingMiddleware(
            _ => throw thrown,
            Substitute.For<ILogger<ExceptionHandlingMiddleware>>());

        await sut.InvokeAsync(context);

        body.Position = 0;
        using var document = JsonDocument.Parse(body);

        // The client reads body.error first, so that field must always be present.
        return (context.Response.StatusCode, document.RootElement.GetProperty("error").GetString()!);
    }
}
