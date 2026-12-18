// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Module.Mfe;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Mfe;

public class MfeDockerEventListenerTests
{
    [Fact]
    public async Task EveryConnection_ConnectsTheEventStreamBeforeTheFullSync()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        var system = Substitute.For<ISystemOperations>();
        dockerClient.Containers.Returns(containers);
        dockerClient.System.Returns(system);

        var steps = new List<string>();
        var sinces = new List<long>();
        var secondSync = new TaskCompletionSource();
        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                lock (steps)
                {
                    steps.Add("sync");
                    if (steps.Count(s => s == "sync") == 2)
                        secondSync.TrySetResult();
                }
                return Task.FromResult<IList<ContainerListResponse>>([]);
            });
        system.MonitorEventsAsync(Arg.Any<ContainerEventsParameters>(), Arg.Any<IProgress<Message>>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                int connection;
                lock (steps)
                {
                    steps.Add("connect");
                    sinces.Add(ParseSince(call.Arg<ContainerEventsParameters>().Since));
                    connection = sinces.Count;
                }
                if (connection == 1)
                {
                    // The first stream ends; the listener reconnects 2 s later.
                    await Task.Delay(200);
                    return;
                }
                await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            });

        var before = MfeDockerEventListener.ToUnixNanos(DateTimeOffset.UtcNow.AddSeconds(-5));
        using var listener = new MfeDockerEventListener(
            dockerClient,
            Substitute.For<IMfeSyncService>(),
            Substitute.For<IServiceScopeFactory>(),
            Options.Create(new MfeOptions()),
            NullLogger<MfeDockerEventListener>.Instance);

        await listener.StartAsync(CancellationToken.None);
        await secondSync.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await listener.StopAsync(CancellationToken.None);

        Assert.Equal(["connect", "sync", "connect", "sync"], steps);
        Assert.All(sinces, since => Assert.InRange(since, before, MfeDockerEventListener.ToUnixNanos(DateTimeOffset.UtcNow)));
    }

    [Fact]
    public void FormatSince_IsUnixSecondsWithNineDecimals()
    {
        Assert.Equal("1765978479.000000042", MfeDockerEventListener.FormatSince(1_765_978_479_000_000_042));
    }

    private static long ParseSince(string since)
    {
        var parts = since.Split('.');
        return long.Parse(parts[0]) * 1_000_000_000 + long.Parse(parts[1]);
    }
}
