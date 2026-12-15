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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;
using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Operations;

public class OperationWorkerTests
{
    private readonly OperationRegistry _registry = new(new OperationEventBus(Substitute.For<ILogger<OperationEventBus>>()),
            Substitute.For<IOperationJournal>(),
            Substitute.For<ILogger<OperationRegistry>>());
    private readonly OperationQueue _queue = new();
    private readonly FakeOpenDeployments _openDeployments = new();
    private readonly RecordingHook _hook = new();

    [Fact]
    public async Task RunsAQueuedOperation_AndRecordsItsResult()
    {
        var stack = new StackDTO { StackName = "my-stack" };
        var handler = new TestHandler { Result = stack };
        await using var worker = StartWorker(handler);

        var operation = await EnqueueAsync(new TestCommand("my-stack"));

        var finished = await WaitForTerminalStateAsync(operation.Id);

        Assert.Equal(OperationState.Succeeded, finished.State);
        Assert.Same(stack, finished.Result);
        Assert.NotNull(finished.StartedAt);
        Assert.Equal("my-stack", handler.SeenProjectName);
    }

    [Fact]
    public async Task AFailingOperation_ReportsTheSameTextTheRequestWouldHaveReturned()
    {
        // Docker's own output, not a generic message: a queued deploy must read exactly like
        // a synchronous one, or the client shows two different errors for the same failure.
        var dockerFailure = new DockerOperationException("my-stack", "up -d", "port is already allocated");
        var handler = new TestHandler { Failure = dockerFailure };
        await using var worker = StartWorker(handler);

        var operation = await EnqueueAsync(new TestCommand("my-stack"));

        var finished = await WaitForTerminalStateAsync(operation.Id);

        Assert.Equal(OperationState.Failed, finished.State);
        Assert.Equal(ExceptionMessageResolver.ToUserMessage(dockerFailure), finished.Error);
        Assert.Contains("port is already allocated", finished.Error);
    }

    [Fact]
    public async Task AThrowingOperation_DoesNotStopTheWorker()
    {
        // A dead consumer loop would leave every later operation Queued forever, which looks
        // to the user like the server silently ignoring them.
        var handler = new TestHandler { Failure = new InvalidOperationException("boom") };
        await using var worker = StartWorker(handler);

        var failing = await EnqueueAsync(new TestCommand("stack-a"));
        await WaitForTerminalStateAsync(failing.Id);

        handler.Failure = null;
        var next = await EnqueueAsync(new TestCommand("stack-b"));

        Assert.Equal(OperationState.Succeeded, (await WaitForTerminalStateAsync(next.Id)).State);
    }

    [Fact]
    public async Task AnOperationWithoutAHandler_FailsInsteadOfDisappearing()
    {
        await using var worker = StartWorker(new TestHandler(), registerHandler: false);

        var operation = await EnqueueAsync(new TestCommand("my-stack"));

        var finished = await WaitForTerminalStateAsync(operation.Id);

        Assert.Equal(OperationState.Failed, finished.State);
        Assert.False(string.IsNullOrWhiteSpace(finished.Error));
    }

    [Fact]
    public async Task FinishingAnOperation_FreesTheStackForTheNextOne()
    {
        await using var worker = StartWorker(new TestHandler());

        var first = await EnqueueAsync(new TestCommand("my-stack"));
        await WaitForTerminalStateAsync(first.Id);

        Assert.True(_registry.Reserve(OperationKind.StopStack, "my-stack", null).Succeeded);
    }

    [Fact]
    public async Task AFailingOperation_EndsWhatItPrepared_WithAnAbort()
    {
        await using var worker = StartWorker(new TestHandler { Failure = new InvalidOperationException("boom") });

        var operation = await EnqueueAsync(new TestCommand("my-stack"), preparedProject: "my-stack");
        await WaitForTerminalStateAsync(operation.Id);

        Assert.Equal(["abort"], _hook.Phases);
        Assert.Equal(operation.Id, _hook.Calls.Single().Deployment.OperationId);
        Assert.Empty(_openDeployments.Rows);
    }

    [Fact]
    public async Task ASucceedingOperation_EndsWhatItPrepared_WithACommit()
    {
        await using var worker = StartWorker(new TestHandler());

        var operation = await EnqueueAsync(new TestCommand("my-stack"), preparedProject: "my-stack");
        await WaitForTerminalStateAsync(operation.Id);

        Assert.Equal(["commit"], _hook.Phases);
        Assert.Empty(_openDeployments.Rows);
    }

    /// <param name="preparedProject">Stands in for a compose run that asked the hooks before the handler failed or finished.</param>
    private async Task<OperationDTO> EnqueueAsync(TestCommand command, string? preparedProject = null)
    {
        var operation = _registry.Reserve(OperationKind.StartStack, command.ProjectName, null).Operation!;

        if (preparedProject is not null)
            await _openDeployments.UpsertAsync(new OpenDeployment
            {
                DeploymentId = operation.Id,
                OperationId = operation.Id,
                ProjectName = preparedProject,
                StackName = preparedProject,
                NetworkName = "prod",
                PackageId = "usecase",
                Hooks = _hook.Name
            }, CancellationToken.None);

        await _queue.EnqueueAsync(new OperationEnvelope(operation.Id, command));
        return operation;
    }

    private async Task<OperationDTO> WaitForTerminalStateAsync(Guid id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        while (!timeout.IsCancellationRequested)
        {
            var operation = _registry.Get(id);
            if (operation is not null && operation.State is not (OperationState.Queued or OperationState.Running))
                return operation;

            await Task.Delay(10, CancellationToken.None);
        }

        throw new TimeoutException($"Operation {id} did not reach a terminal state.");
    }

    private WorkerHandle StartWorker(TestHandler handler, bool registerHandler = true)
    {
        var services = new ServiceCollection();
        services.AddScoped<ICurrentActor>(_ => Substitute.For<ICurrentActor>());
        services.AddScoped<ICurrentOperation, CurrentOperation>();
        services.AddSingleton<IOpenDeploymentRepository>(_openDeployments);
        services.AddSingleton<IStackLifecycleHook>(_hook);
        services.AddScoped<StackLifecycleDispatcher>();
        services.AddScoped<DeploymentTransaction>();
        services.AddLogging();

        if (registerHandler)
            services.AddScoped<IOperationHandler<TestCommand>>(_ => handler);

        var provider = services.BuildServiceProvider();

        var worker = new OperationWorker(
            _queue,
            _registry,
            provider.GetRequiredService<IServiceScopeFactory>(),
            Substitute.For<ILogger<OperationWorker>>());

        worker.StartAsync(CancellationToken.None);

        return new WorkerHandle(worker, provider);
    }

    private sealed record TestCommand(string ProjectName) : IOperationCommand;

    private sealed class TestHandler : IOperationHandler<TestCommand>
    {
        public StackDTO? Result { get; init; }
        public Exception? Failure { get; set; }
        public string? SeenProjectName { get; private set; }

        public Task<StackDTO?> HandleAsync(TestCommand command, IOperationContext context, CancellationToken ct)
        {
            SeenProjectName = command.ProjectName;

            if (Failure is not null)
                throw Failure;

            context.Report("Working");
            return Task.FromResult(Result);
        }
    }

    private sealed class WorkerHandle(OperationWorker worker, ServiceProvider provider) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
            await provider.DisposeAsync();
        }
    }
}
