// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Microsoft.Extensions.Logging;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Operations;

public class OperationRegistryTests
{
    private readonly OperationRegistry _registry =
        new(new OperationEventBus(Substitute.For<ILogger<OperationEventBus>>()),
            Substitute.For<IOperationJournal>(),
            Substitute.For<ILogger<OperationRegistry>>());

    [Fact]
    public void Reserve_AcceptsTheFirstOperationForAProject()
    {
        var reservation = _registry.Reserve(OperationKind.StartStack, "my-stack", null);

        Assert.True(reservation.Succeeded);
        Assert.Equal(OperationState.Queued, reservation.Operation!.State);
        Assert.Equal("my-stack", reservation.Operation.ProjectName);
    }

    [Fact]
    public void Reserve_RefusesASecondOperationForTheSameProject()
    {
        var first = _registry.Reserve(OperationKind.StartStack, "my-stack", null);

        var second = _registry.Reserve(OperationKind.StopStack, "my-stack", null);

        Assert.False(second.Succeeded);
        Assert.Equal(first.Operation!.Id, second.ConflictingOperationId);
    }

    [Fact]
    public void Reserve_AllowsDifferentProjectsAtTheSameTime()
    {
        Assert.True(_registry.Reserve(OperationKind.StartStack, "stack-a", null).Succeeded);
        Assert.True(_registry.Reserve(OperationKind.StartStack, "stack-b", null).Succeeded);
    }

    [Theory]
    [InlineData(OperationState.Succeeded)]
    [InlineData(OperationState.Failed)]
    [InlineData(OperationState.Canceled)]
    public void FinishingAnOperation_FreesTheProject(OperationState terminalState)
    {
        var first = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;

        Complete(first.Id, terminalState);

        Assert.True(_registry.Reserve(OperationKind.StopStack, "my-stack", null).Succeeded);
    }

    [Fact]
    public void AnEarlierOperationFinishing_DoesNotFreeALaterOperationsProject()
    {
        // Guards the claim against a stale release: the second operation owns the project now.
        var first = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;
        _registry.MarkSucceeded(first.Id, null);
        var second = _registry.Reserve(OperationKind.StopStack, "my-stack", null).Operation!;

        _registry.MarkSucceeded(first.Id, null);

        var third = _registry.Reserve(OperationKind.RestartStack, "my-stack", null);
        Assert.False(third.Succeeded);
        Assert.Equal(second.Id, third.ConflictingOperationId);
    }

    [Fact]
    public void Abandon_FreesTheProject_ForWorkThatWasNeverQueued()
    {
        var operation = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;

        _registry.Abandon(operation.Id);

        Assert.Null(_registry.Get(operation.Id));
        Assert.True(_registry.Reserve(OperationKind.StopStack, "my-stack", null).Succeeded);
    }

    [Fact]
    public void Get_ReturnsNull_ForAnOperationThisServerNeverSaw()
        // Unknown must stay unknown: answering with a made-up state would have the client
        // trust a progress view over the live Docker state.
        => Assert.Null(_registry.Get(Guid.NewGuid()));

    [Fact]
    public void MarkFailed_KeepsTheErrorText()
    {
        var operation = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;

        _registry.MarkFailed(operation.Id, "port is already allocated");

        var read = _registry.Get(operation.Id)!;
        Assert.Equal(OperationState.Failed, read.State);
        Assert.Equal("port is already allocated", read.Error);
        Assert.NotNull(read.FinishedAt);
    }

    [Fact]
    public void ATerminalOperation_IgnoresLaterUpdates()
    {
        var operation = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;
        _registry.MarkSucceeded(operation.Id, null);

        _registry.MarkFailed(operation.Id, "too late");
        _registry.Report(operation.Id, "too late");

        var read = _registry.Get(operation.Id)!;
        Assert.Equal(OperationState.Succeeded, read.State);
        Assert.Null(read.Error);
        Assert.Null(read.Step);
    }

    [Fact]
    public void Get_ReturnsASnapshot_NotTheLiveOperation()
    {
        var operation = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;
        var before = _registry.Get(operation.Id)!;

        _registry.Report(operation.Id, "Pulling images");

        // Callers must not see a state they did not read, nor be able to write one back.
        Assert.Null(before.Step);
        Assert.Equal("Pulling images", _registry.Get(operation.Id)!.Step);
    }

    [Fact]
    public void GetCancellationToken_IsLive_WhileRunning_AndInert_Afterwards()
    {
        var operation = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;

        Assert.True(_registry.GetCancellationToken(operation.Id).CanBeCanceled);

        _registry.MarkSucceeded(operation.Id, null);

        Assert.False(_registry.GetCancellationToken(operation.Id).CanBeCanceled);
    }

    [Fact]
    public void Prune_DropsFinishedOperations_AndKeepsUnfinishedOnes()
    {
        var finished = _registry.Reserve(OperationKind.StartStack, "stack-a", null).Operation!;
        var running = _registry.Reserve(OperationKind.StartStack, "stack-b", null).Operation!;
        _registry.MarkSucceeded(finished.Id, null);

        _registry.Prune(DateTime.UtcNow.AddHours(1));

        Assert.Null(_registry.Get(finished.Id));
        Assert.NotNull(_registry.Get(running.Id));
    }

    [Fact]
    public void Prune_KeepsFinishedOperations_WithinTheirRetention()
    {
        var operation = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;
        _registry.MarkSucceeded(operation.Id, null);

        _registry.Prune(DateTime.UtcNow);

        Assert.NotNull(_registry.Get(operation.Id));
    }

    [Fact]
    public void AppendLog_KeepsTheTranscript_InOrder()
    {
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;

        _registry.AppendLog(operation.Id, "stdout", "Pulling api");
        _registry.AppendLog(operation.Id, "stderr", "pull access denied");

        var log = _registry.GetLog(operation.Id);

        Assert.Equal([0, 1], log.Select(l => l.Index));
        Assert.Equal(["Pulling api", "pull access denied"], log.Select(l => l.Text));
        Assert.Equal(["stdout", "stderr"], log.Select(l => l.Stream));
    }

    [Fact]
    public void GetLog_CanSkipWhatTheCallerAlreadyHas()
    {
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;
        _registry.AppendLog(operation.Id, "stdout", "first");
        _registry.AppendLog(operation.Id, "stdout", "second");

        Assert.Equal(["second"], _registry.GetLog(operation.Id, afterIndex: 0).Select(l => l.Text));
    }

    [Fact]
    public void TheTranscript_SurvivesAFailure()
    {
        // It is the whole reason for keeping finished operations around: a deployment that
        // failed has to still explain itself afterwards.
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;
        _registry.AppendLog(operation.Id, "stderr", "pull access denied");

        _registry.MarkFailed(operation.Id, "Docker 'up -d' failed");

        Assert.Equal(["pull access denied"], _registry.GetLog(operation.Id).Select(l => l.Text));
    }

    [Fact]
    public void TheTranscript_IsDropped_WhenTheOperationSucceeds()
    {
        // Nobody re-reads the output of a deployment that worked, and keeping it means holding
        // every image pull's progress in memory for as long as the operation is tracked.
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;
        _registry.AppendLog(operation.Id, "stdout", "Pulling api");

        _registry.MarkSucceeded(operation.Id, null);

        Assert.Empty(_registry.GetLog(operation.Id));
    }

    [Fact]
    public void Warnings_SurviveASuccess()
    {
        // A deploy whose follow-up step failed succeeds, and the warning is why someone looks.
        var operation = _registry.Reserve(OperationKind.UpdateStack, "my-stack", null).Operation!;
        _registry.AppendLog(operation.Id, "stdout", "pulling");
        _registry.AppendLog(operation.Id, OperationLogLine.WarningStream, "plugin host sync pending");

        _registry.MarkSucceeded(operation.Id, null);

        Assert.Equal(["plugin host sync pending"], _registry.Get(operation.Id)!.Warnings);
        Assert.Single(_registry.GetLog(operation.Id));
    }

    [Fact]
    public void GetLog_IsEmpty_ForAnUnknownOperation()
        => Assert.Empty(_registry.GetLog(Guid.NewGuid()));

    [Fact]
    public void RequestCancel_SignalsTheOperationsToken()
    {
        // The handler is what turns this into a stopped compose run; all the registry does is
        // say so, which is why the state is still Running when this returns.
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;
        _registry.MarkRunning(operation.Id);

        Assert.True(_registry.RequestCancel(operation.Id));
        Assert.True(_registry.GetCancellationToken(operation.Id).IsCancellationRequested);
        Assert.Equal(OperationState.Running, _registry.Get(operation.Id)!.State);
        Assert.NotNull(_registry.Get(operation.Id)!.CancelRequestedAt);
    }

    [Fact]
    public void RequestCancel_EndsAQueuedOperation_AndFreesTheProject()
    {
        // No worker may ever pick it up when all of them are busy elsewhere.
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;

        Assert.True(_registry.RequestCancel(operation.Id));

        Assert.Equal(OperationState.Canceled, _registry.Get(operation.Id)!.State);
        Assert.True(_registry.Reserve(OperationKind.DeleteStack, "my-stack", null).Succeeded);
    }

    [Fact]
    public void ForceCancel_EndsARunningOperation_ThatDoesNotStop()
    {
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;
        _registry.MarkRunning(operation.Id);

        Assert.True(_registry.ForceCancel(operation.Id));

        Assert.Equal(OperationState.Canceled, _registry.Get(operation.Id)!.State);
        Assert.True(_registry.Reserve(OperationKind.DeleteStack, "my-stack", null).Succeeded);

        // The handler that wakes up later no longer changes the outcome.
        _registry.MarkSucceeded(operation.Id, null);
        Assert.Equal(OperationState.Canceled, _registry.Get(operation.Id)!.State);
    }

    [Fact]
    public void RequestCancel_Refuses_AnOperationThatAlreadyFinished()
    {
        var operation = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;
        _registry.MarkSucceeded(operation.Id, null);

        Assert.False(_registry.RequestCancel(operation.Id));
    }

    [Fact]
    public void RequestCancel_Refuses_AnUnknownOperation()
        => Assert.False(_registry.RequestCancel(Guid.NewGuid()));

    [Fact]
    public void GetLatestForProject_ReturnsTheNewestOperation_RunningOrNot()
    {
        var first = _registry.Reserve(OperationKind.CreateStack, "my-stack", null).Operation!;
        _registry.MarkFailed(first.Id, "boom");
        var second = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;

        Assert.Equal(second.Id, _registry.GetLatestForProject("my-stack")!.Id);

        _registry.MarkSucceeded(second.Id, null);

        // Still the newest one - that is what tells the stack view whether the last attempt worked.
        Assert.Equal(second.Id, _registry.GetLatestForProject("my-stack")!.Id);
        Assert.Null(_registry.GetLatestForProject("other-stack"));
    }

    [Fact]
    public void GetActiveForProject_NamesTheOperationHoldingTheProject()
    {
        var operation = _registry.Reserve(OperationKind.StartStack, "my-stack", null).Operation!;

        Assert.Equal(operation.Id, _registry.GetActiveForProject("my-stack")!.Id);
        Assert.Null(_registry.GetActiveForProject("other-stack"));
    }

    private void Complete(Guid id, OperationState terminalState)
    {
        switch (terminalState)
        {
            case OperationState.Succeeded:
                _registry.MarkSucceeded(id, null);
                break;
            case OperationState.Failed:
                _registry.MarkFailed(id, "failed");
                break;
            default:
                _registry.MarkCanceled(id);
                break;
        }
    }
}
