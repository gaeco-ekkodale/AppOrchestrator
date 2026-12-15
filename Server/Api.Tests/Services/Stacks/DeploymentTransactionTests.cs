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
using Gaeco.AppOrchestrator.Api.Core.Exceptions;
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Storage;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Docker.DotNet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

/// <summary>
/// The lifecycle hooks see a deployment as a transaction: asked before every compose run of an
/// operation, told once at the end whether it worked, always under the same id.
/// </summary>
public class DeploymentTransactionTests : IDisposable
{
    private const string Project = "orch-prod-usecase";

    private readonly string _workspace = Directory.CreateTempSubdirectory("orch-transaction-tests").FullName;
    private readonly IDockerComposeCommandRunner _runner = Substitute.For<IDockerComposeCommandRunner>();
    private readonly IStackRepository _stacks = Substitute.For<IStackRepository>();
    private readonly FakeOpenDeployments _openDeployments = new();
    private readonly Queue<int> _upExitCodes = new();

    public DeploymentTransactionTests()
    {
        _stacks.GetAsync(Project, Arg.Any<CancellationToken>()).Returns(Deployments.Stack(Project));
        _runner.RunComposeConfigAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>())
            .Returns(new DockerComposeCommandResult(0,
                """{ "services": { "usecase-server": { "labels": { "app.client": "" } } } }""", "", "docker compose config"));
        _runner.RunComposeUpAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(),
                Arg.Any<ComposeRecreate>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<TimeSpan?>(),
                Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var exitCode = _upExitCodes.Count > 0 ? _upExitCodes.Dequeue() : 0;
                return new DockerComposeCommandResult(exitCode, "", exitCode == 0 ? "" : "container exited", "docker compose up -d");
            });
    }

    public void Dispose() => Directory.Delete(_workspace, recursive: true);

    [Fact]
    public async Task WhenPrepareFails_NothingStarts_AndTheHooksHearAnAbort()
    {
        var recorder = new RecordingHook("a-recorder");
        var operation = Operation(recorder, new BlockingHook("b-blocker"));

        await Assert.ThrowsAsync<StackLifecycleBlockingException>(() => operation.UpAsync());
        await operation.Transaction.CompleteAsync(succeeded: false);

        await _runner.DidNotReceiveWithAnyArgs().RunComposeUpAsync(default!, default!, default!);
        Assert.Equal(["prepare", "abort"], recorder.Phases);
        Assert.Empty(_openDeployments.Rows);
    }

    [Fact]
    public async Task WhenTheStartFails_TheHooksHearAnAbort_NotACommit()
    {
        var recorder = new RecordingHook();
        var operation = Operation(recorder);
        _upExitCodes.Enqueue(1);

        await Assert.ThrowsAsync<DockerOperationException>(() => operation.UpAsync());
        await operation.Transaction.CompleteAsync(succeeded: false);

        Assert.Equal(["prepare", "abort"], recorder.Phases);
        Assert.All(recorder.Calls, c => Assert.Equal(operation.Context.OperationId, c.Deployment.OperationId));
    }

    [Fact]
    public async Task WhenTheStackRuns_TheHooksHearOneCommit_UnderTheSameId()
    {
        var recorder = new RecordingHook();
        var operation = Operation(recorder);

        await operation.UpAsync();
        await operation.Transaction.CommitAsync(Project);
        await operation.Transaction.CompleteAsync(succeeded: true);

        Assert.Equal(["prepare", "commit"], recorder.Phases);
        Assert.Equal(recorder.Calls[0].Deployment.OperationId, recorder.Calls[1].Deployment.OperationId);
        Assert.Empty(_openDeployments.Rows);
    }

    [Fact]
    public async Task AFailedUpdate_StartsThePreviousVersionUnderTheSameId_ThenAborts()
    {
        var recorder = new RecordingHook();
        var operation = Operation(recorder);
        _upExitCodes.Enqueue(1);
        var stack = Deployments.Stack(Project);

        var backups = Substitute.For<IStackBackups>();
        backups.CaptureAsync(stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, null, Arg.Any<CancellationToken>())
            .Returns(BackupTestData.Manifest(Project, BackupReason.BeforeUpdate));
        var files = Substitute.For<IFileService>();
        files.GetInternalWorkspacePath(Project).Returns(_workspace);
        var update = new StackBackupService(
            files, operation.Executor, Substitute.For<IStackValuesService>(), backups,
            Substitute.For<IDockerProjectService>(),
            new BackupStore(Options.Create(new OrchestratorOptions { BackupRoot = Path.Combine(_workspace, "backups") }),
                Substitute.For<ILogger<BackupStore>>()),
            Substitute.For<ILogger<StackBackupService>>());

        await Assert.ThrowsAsync<DockerOperationException>(() => update.ApplyWithBackupAsync(
            stack, new MemoryStream(), new Dictionary<string, string>(), StackRevisionReason.Updated, "2.0.0", "prod",
            ct: TestContext.Current.CancellationToken));
        await operation.Transaction.CompleteAsync(succeeded: false);

        // The new version, then the previous one again, then the end of the transaction.
        Assert.Equal(["prepare", "prepare", "abort"], recorder.Phases);
        Assert.Single(recorder.Calls.Select(c => c.Deployment.OperationId).Distinct());
    }

    [Fact]
    public async Task OnlyHooksThatTookPart_HearHowItEnded()
    {
        var bystander = new RecordingHook("bystander", prepare: _ => null);
        var participant = new RecordingHook("participant");
        var operation = Operation(bystander, participant);

        await operation.UpAsync();
        await operation.Transaction.CompleteAsync(succeeded: true);

        Assert.Equal(["prepare"], bystander.Phases);
        Assert.Equal(["prepare", "commit"], participant.Phases);
    }

    [Fact]
    public async Task AHookThatTookPartEarlierInTheOperation_StillHearsTheAbort()
    {
        // The previous version may carry no labels the hook cares about; what the new one
        // prepared still has to be taken back.
        var asked = 0;
        var hook = new RecordingHook(prepare: _ => ++asked == 1 ? new Dictionary<string, IReadOnlyDictionary<string, string>>() : null);
        var operation = Operation(hook);
        _upExitCodes.Enqueue(1);

        await Assert.ThrowsAsync<DockerOperationException>(() => operation.UpAsync());
        await operation.UpAsync();
        await operation.Transaction.CompleteAsync(succeeded: false);

        Assert.Equal(["prepare", "prepare", "abort"], hook.Phases);
    }

    [Fact]
    public async Task AnInterruptedDeployment_IsResetWithAnAbort()
    {
        var recorder = new RecordingHook();
        var interrupted = Operation(recorder);
        await interrupted.UpAsync();

        // A new process: nothing in memory, only the stored open deployment.
        var (afterRestart, _) = Deployments.Transaction(_openDeployments, new RecordingOperationContext(), recorder);
        await afterRestart.ResetAsync(interrupted.Context.OperationId);

        Assert.Equal(["prepare", "abort"], recorder.Phases);
        Assert.Equal(interrupted.Context.OperationId, recorder.Calls[1].Deployment.OperationId);
        Assert.Empty(_openDeployments.Rows);
    }

    [Fact]
    public async Task ARetry_PreparesAgainUnderTheInterruptedId_AndCommits()
    {
        var recorder = new RecordingHook();
        var interrupted = Operation(recorder);
        await interrupted.UpAsync();

        var retry = Operation(recorder);
        var deployment = Substitute.For<IStackDeploymentService>();
        deployment.RedeployAsync(Project, Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => retry.UpAsync());

        await new ResumeDeploymentHandler(deployment, _stacks, _openDeployments, retry.Current, retry.Transaction, Dispatcher())
            .HandleAsync(new ResumeDeploymentCommand(interrupted.Context.OperationId), retry.Context, TestContext.Current.CancellationToken);
        await retry.Transaction.CompleteAsync(succeeded: true);

        Assert.Equal(["prepare", "prepare", "commit"], recorder.Phases);
        Assert.All(recorder.Calls, c => Assert.Equal(interrupted.Context.OperationId, c.Deployment.OperationId));
        Assert.Empty(_openDeployments.Rows);
    }

    [Fact]
    public async Task ARetry_OfAnOperationThatPreparedNothing_IsRefused()
    {
        var retry = Operation();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ResumeDeploymentHandler(Substitute.For<IStackDeploymentService>(), _stacks, _openDeployments,
                    retry.Current, retry.Transaction, Dispatcher())
                .HandleAsync(new ResumeDeploymentCommand(Guid.NewGuid()), retry.Context, TestContext.Current.CancellationToken));
    }

    private OperationUnderTest Operation(params IStackLifecycleHook[] hooks)
    {
        var context = new RecordingOperationContext();
        var (transaction, current) = Deployments.Transaction(_openDeployments, context, hooks);
        var environment = Substitute.For<IComposeEnvironmentBuilder>();
        environment.BuildAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => new Dictionary<string, string>());

        var executor = new ComposeOperationExecutor(
            environment, _runner, _stacks, Substitute.For<INetworkRepository>(), transaction,
            new FileService(Substitute.For<IDockerClient>(), Substitute.For<ILogger<FileService>>(),
                Options.Create(new OrchestratorOptions { RootPath = _workspace })),
            Substitute.For<ILogger<ComposeOperationExecutor>>());

        return new OperationUnderTest(context, current, transaction, executor, _workspace);
    }

    private static StackLifecycleDispatcher Dispatcher() =>
        new([], Substitute.For<ILogger<StackLifecycleDispatcher>>());

    private sealed record OperationUnderTest(
        RecordingOperationContext Context, ICurrentOperation Current, DeploymentTransaction Transaction,
        ComposeOperationExecutor Executor, string Workspace)
    {
        public Task UpAsync() => Executor.ExecuteUpAsync(Workspace, Project, "prod", "up -d");
    }

    private sealed class BlockingHook(string name) : IStackLifecycleHook
    {
        public string Name => name;

        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?> OnBeforeDeployAsync(
            StackDeployment deployment, CancellationToken ct)
            => throw new StackLifecycleBlockingException(Name, "Refused.");

        public Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct) => Task.CompletedTask;
    }
}
