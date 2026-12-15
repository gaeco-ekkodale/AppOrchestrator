// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Module.Mfe;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Mfe;

/// <summary>
/// The module's half of the lifecycle contract: a sync failure is a warning on the operation
/// or only a line in the log, never a failed deployment.
/// </summary>
public class MfeStackLifecycleHookTests
{
    private readonly IMfeSyncService _sync = Substitute.For<IMfeSyncService>();
    private readonly RecordingReporter _reporter = new();

    [Fact]
    public async Task AFailingSync_WarnsOnTheOperation_ButDoesNotFailIt()
    {
        // The containers are up: the deploy succeeded, the sync is retried later.
        GivenSyncThrows(new HttpRequestException("host unreachable"));

        await Hook().OnAfterDeployAsync(Context(), CancellationToken.None);

        var warning = Assert.Single(_reporter.Warnings);
        Assert.Contains("host unreachable", warning);
        Assert.Contains("is deployed", warning);
    }

    [Fact]
    public async Task AFailingSync_IsOnlyLogged_WhenBlockingIsTurnedOff()
    {
        GivenSyncThrows(new HttpRequestException("host unreachable"));

        await Hook(blockOnFailure: false).OnAfterDeployAsync(Context(), CancellationToken.None);

        Assert.Contains(_reporter.Lines, line => line.Text.Contains("host unreachable"));
        Assert.Empty(_reporter.Warnings);
    }

    [Fact]
    public async Task ACancelledSync_StaysACancellation()
    {
        // Otherwise a server shutdown reaches the user as a plugin host failure.
        GivenSyncThrows(new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => Hook().OnAfterDeployAsync(Context(), CancellationToken.None));
    }

    [Fact]
    public async Task AStackWithoutAnEnvironment_IsNotSyncedAtAll()
    {
        // There is no network to find a host in, so there is nothing to tell.
        await Hook().OnAfterDeployAsync(Context(networkName: ""), CancellationToken.None);

        await _sync.DidNotReceiveWithAnyArgs().SyncAfterDeployAsync(default!, default!, default);
        Assert.Empty(_reporter.Steps);
    }

    [Fact]
    public async Task ARemoval_NeverBlocks()
    {
        // The stack is already gone. There is no operation left to fail.
        _sync.SyncNetworkAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new HttpRequestException("host unreachable"));

        await Hook().OnAfterDeleteAsync(Context(), CancellationToken.None);

        Assert.Contains(_reporter.Lines, line => line.Text.Contains("host unreachable"));
    }

    private void GivenSyncThrows(Exception error) =>
        _sync.SyncAfterDeployAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw error);

    private MfeStackLifecycleHook Hook(bool blockOnFailure = true) => new(
        _sync,
        Options.Create(new MfeOptions { BlockDeploymentOnSyncFailure = blockOnFailure }),
        Substitute.For<ILogger<MfeStackLifecycleHook>>());

    private StackLifecycleContext Context(string networkName = "prod") => new(
        "orch-prod-my-stack", "my-stack", networkName, StackLifecycleTrigger.Created, _reporter);

    private sealed class RecordingReporter : IStackLifecycleReporter
    {
        public List<string> Steps { get; } = [];

        public List<(string Stream, string Text)> Lines { get; } = [];

        public void Report(string step) => Steps.Add(step);

        public void Log(string stream, string text) => Lines.Add((stream, text));

        public List<string> Warnings { get; } = [];

        public void Warn(string message) => Warnings.Add(message);
    }
}
