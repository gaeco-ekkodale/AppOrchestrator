// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Docker;

public class StackStatusEvaluatorTests
{
    [Fact]
    public void NoContainers_IsUnknown()
        => Assert.Equal(StackStatus.Unknown, StackStatusEvaluator.Evaluate(State()));

    [Fact]
    public void AllRunningWithoutHealthchecks_IsRunning()
        // Nothing vouched for these containers, so "running" is the strongest honest claim.
        => Assert.Equal(StackStatus.Running, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running), Container(ContainerState.Running))));

    [Fact]
    public void AllHealthchecksPassing_IsHealthy()
        => Assert.Equal(StackStatus.Healthy, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Healthy), Container(ContainerState.Healthy))));

    [Fact]
    public void OneHealthcheckAmongPlainContainers_IsStillHealthy()
        // Most stacks define a healthcheck on their main service only; that check passing
        // is the useful signal, and demanding one per container would hide it.
        => Assert.Equal(StackStatus.Healthy, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Healthy), Container(ContainerState.Running))));

    [Fact]
    public void UnhealthyOutranksHealthy()
        => Assert.Equal(StackStatus.Unhealthy, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Healthy), Container(ContainerState.Unhealthy))));

    [Fact]
    public void StartingOutranksHealthy()
        => Assert.Equal(StackStatus.Starting, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Healthy), Container(ContainerState.Starting))));

    [Fact]
    public void HealthyContainerCountsAsUp()
        => Assert.Equal(StackStatus.Partial, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Healthy), Exited(0))));

    [Fact]
    public void AnyUnhealthyContainer_MakesTheStackUnhealthy()
        => Assert.Equal(StackStatus.Unhealthy, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running), Container(ContainerState.Unhealthy))));

    [Fact]
    public void HealthchecksStillStarting_ReadAsStarting()
        // Normal right after a deploy — reporting Running would be premature.
        => Assert.Equal(StackStatus.Starting, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running), Container(ContainerState.Starting))));

    [Fact]
    public void UnhealthyOutranksStarting()
        => Assert.Equal(StackStatus.Unhealthy, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Starting), Container(ContainerState.Unhealthy))));

    [Fact]
    public void SomeUp_IsPartial()
        => Assert.Equal(StackStatus.Partial, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running), Exited(0))));

    [Fact]
    public void UnhealthyContainerStillCountsAsUp_ForPartial()
        // It is up, just failing its check — the stack is not partially deployed.
        => Assert.Equal(StackStatus.Unhealthy, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Unhealthy), Container(ContainerState.Unhealthy))));

    [Fact]
    public void AllStoppedCleanly_IsStopped()
        => Assert.Equal(StackStatus.Stopped, StackStatusEvaluator.Evaluate(
            State(Exited(0), Exited(0))));

    [Fact]
    public void StoppedWithNonZeroExitCode_IsError()
        // The difference between a stack someone stopped and one that crashed.
        => Assert.Equal(StackStatus.Error, StackStatusEvaluator.Evaluate(
            State(Exited(0), Exited(137))));

    [Fact]
    public void DeadContainer_IsError()
        => Assert.Equal(StackStatus.Error, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Dead))));

    [Fact]
    public void RestartingContainers_AreStarting()
        => Assert.Equal(StackStatus.Starting, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Restarting))));

    [Fact]
    public void ACreatedContainerThatNobodyIsStarting_IsAnError_NotStarting()
        // While a deploy runs, the operation answers instead of this. Reaching here in
        // "created" therefore means the deploy stopped and left the container behind - calling
        // that "starting" promises something that is never going to happen.
        => Assert.Equal(StackStatus.Error, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Created))));

    [Fact]
    public void AFailedDeployThatLeftAContainerBehind_ReportsFailed()
    {
        // The reported case: "docker compose up" could not bind the port, so compose created
        // the container and never started it. The stack showed Starting indefinitely, because
        // a created container outranked the operation that had already failed.
        var state = State(Container(ContainerState.Created));
        var operation = Operation(OperationKind.CreateStack, OperationState.Failed);

        Assert.Equal(StackStatus.Failed, StackStatusEvaluator.Evaluate(state, operation));
    }

    [Fact]
    public void AFailedOperationOnAPartlyRunningStack_ReportsFailed()
        // Half up after a failure is not "partial", it is a deployment that did not finish.
        => Assert.Equal(StackStatus.Failed, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running), Container(ContainerState.Created)),
            Operation(OperationKind.UpdateStack, OperationState.Failed)));

    [Fact]
    public void Apply_FillsStateAndCountsOnTheDto()
    {
        var dto = new StackDTO();

        StackStatusEvaluator.Apply(dto, State(Container(ContainerState.Running), Exited(0), Exited(0)));

        Assert.Equal(StackStatus.Partial, dto.Status);
        Assert.Equal(3, dto.ContainerCount);
        Assert.Equal(1, dto.RunningContainerCount);
    }

    [Theory]
    [InlineData(OperationKind.CreateStack, StackStatus.Installing)]
    [InlineData(OperationKind.CreateCustomStack, StackStatus.Installing)]
    [InlineData(OperationKind.CloneStack, StackStatus.Installing)]
    [InlineData(OperationKind.UpdateStack, StackStatus.Updating)]
    [InlineData(OperationKind.UpdateStackCompose, StackStatus.Updating)]
    [InlineData(OperationKind.DeleteStack, StackStatus.Deleting)]
    [InlineData(OperationKind.DeleteStackVolumes, StackStatus.Deleting)]
    [InlineData(OperationKind.StartStack, StackStatus.Starting)]
    [InlineData(OperationKind.RestartStack, StackStatus.Starting)]
    [InlineData(OperationKind.StopStack, StackStatus.Stopping)]
    public void ARunningOperation_DecidesTheState(OperationKind kind, StackStatus expected)
        // While compose recreates containers one at a time the raw Docker view flickers
        // between Partial and Running, which reads as instability rather than progress.
        => Assert.Equal(expected, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running), Exited(0)),
            Operation(kind, OperationState.Running)));

    [Fact]
    public void AFinishedOperation_DoesNotOverrideTheContainers()
        => Assert.Equal(StackStatus.Running, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running)),
            Operation(OperationKind.UpdateStack, OperationState.Succeeded)));

    [Fact]
    public void AStackWhoseDeploymentFailed_ReportsFailed_NotUnknown()
        // The row exists but nothing was ever deployed. Saying "unknown" would hide the
        // failure; the user has to be able to see it, open the log and fix the config.
        => Assert.Equal(StackStatus.Failed, StackStatusEvaluator.Evaluate(
            State(),
            Operation(OperationKind.CreateStack, OperationState.Failed)));

    [Fact]
    public void AFailedOperationOnARunningStack_LeavesTheStatusAlone()
        // A failed stop or update does not make a running stack failed - its
        // containers are up, and that is what the status describes.
        => Assert.Equal(StackStatus.Running, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Running)),
            Operation(OperationKind.StopStack, OperationState.Failed)));

    [Fact]
    public void Apply_ExposesTheActiveOperation_AndAlwaysTheLatestOne()
    {
        var dto = new StackDTO();
        var running = Operation(OperationKind.CreateStack, OperationState.Running);

        StackStatusEvaluator.Apply(dto, State(), running);

        Assert.Equal(running.Id, dto.ActiveOperationId);
        Assert.Equal(running.Id, dto.LastOperationId);

        var finished = Operation(OperationKind.CreateStack, OperationState.Failed);
        StackStatusEvaluator.Apply(dto, State(), finished);

        // Nothing is running any more, but the client still needs a way to reach the output.
        Assert.Null(dto.ActiveOperationId);
        Assert.Equal(finished.Id, dto.LastOperationId);
    }

    private static OperationDTO Operation(OperationKind kind, OperationState state) => new()
    {
        Id = Guid.NewGuid(),
        Kind = kind,
        State = state,
        ProjectName = "orch-demo",
        EnqueuedAt = DateTime.UtcNow
    };

    [Fact]
    public void Apply_UsesTheRunningOperation_ButStillReportsRealContainerCounts()
    {
        var dto = new StackDTO();

        StackStatusEvaluator.Apply(
            dto,
            State(Container(ContainerState.Running), Exited(0)),
            Operation(OperationKind.UpdateStack, OperationState.Running));

        Assert.Equal(StackStatus.Updating, dto.Status);
        Assert.Equal(2, dto.ContainerCount);
        Assert.Equal(1, dto.RunningContainerCount);
    }

    [Fact]
    public void FinishedOneShotJobs_AreNotMissing()
        => Assert.Equal(StackStatus.Healthy, StackStatusEvaluator.Evaluate(
            State(Container(ContainerState.Healthy), CompletedJob(), CompletedJob())));

    [Fact]
    public void OnlyFinishedOneShotJobs_IsStopped()
        => Assert.Equal(StackStatus.Stopped, StackStatusEvaluator.Evaluate(State(CompletedJob())));

    private static ContainerRuntimeInfo CompletedJob() => new(ContainerState.Exited, 0, IsCompletedJob: true);

    private static ProjectRuntimeState State(params ContainerRuntimeInfo[] containers) => new(containers);

    private static ContainerRuntimeInfo Container(ContainerState state) => new(state, null);

    private static ContainerRuntimeInfo Exited(int exitCode) => new(ContainerState.Exited, exitCode);

    [Fact]
    public void Apply_OmitsTheOperation_WhenItSucceeded()
    {
        // The chip links to the operation's output, and a successful one keeps none - so the
        // link would open an empty panel.
        var dto = new StackDTO();

        StackStatusEvaluator.Apply(
            dto,
            State(Container(ContainerState.Running)),
            Operation(OperationKind.UpdateStack, OperationState.Succeeded));

        Assert.Null(dto.LastOperationId);
        Assert.Null(dto.ActiveOperationId);
    }

    [Fact]
    public void Apply_ReportsTheOperation_WhenItFailed()
    {
        var failed = Operation(OperationKind.UpdateStack, OperationState.Failed);
        var dto = new StackDTO();

        StackStatusEvaluator.Apply(dto, State(Container(ContainerState.Running)), failed);

        Assert.Equal(failed.Id, dto.LastOperationId);
    }
}
