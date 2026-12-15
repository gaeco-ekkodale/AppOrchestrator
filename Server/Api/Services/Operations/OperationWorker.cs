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
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <summary>
/// Drains the operation queue and runs each command in its own DI scope.
///
/// Concurrency is bounded by the number of consumer loops. Two operations on the same stack
/// cannot collide regardless: the registry refuses to accept a second one while the first
/// still holds the project.
/// </summary>
public sealed class OperationWorker(
    IOperationQueue queue,
    IOperationRegistry registry,
    IServiceScopeFactory scopeFactory,
    ILogger<OperationWorker> logger)
    : BackgroundService
{
    /// <summary>
    /// How many operations may run at once. Docker itself serialises much of the real work,
    /// so a handful of loops is plenty and keeps image pulls from starving each other.
    /// </summary>
    private const int ConsumerCount = 4;

    /// <summary>How often finished operations are swept out of the registry.</summary>
    private static readonly TimeSpan PruneInterval = TimeSpan.FromMinutes(1);

    /// <summary>Resolved handler entry points, keyed by command type.</summary>
    private static readonly ConcurrentDictionary<Type, (Type HandlerType, MethodInfo Method)> HandlerCache = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var loops = Enumerable.Range(0, ConsumerCount)
            .Select(_ => ConsumeAsync(stoppingToken))
            .Append(PruneLoopAsync(stoppingToken))
            .ToArray();

        await Task.WhenAll(loops);
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var envelope in queue.ReadAllAsync(stoppingToken))
                await RunAsync(envelope, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>
    /// Runs one operation. Never throws: a worker loop that dies takes every later operation
    /// with it, and the failure would show up as operations that stay Queued forever.
    /// </summary>
    private async Task RunAsync(OperationEnvelope envelope, CancellationToken stoppingToken)
    {
        var operationId = envelope.OperationId;

        // Cancelled while it waited in the queue.
        if (registry.Get(operationId) is { State: not OperationState.Queued })
            return;

        // Never the request token — the caller got its 202 and has very likely disconnected.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken, registry.GetCancellationToken(operationId));

        await using var scope = scopeFactory.CreateAsyncScope();
        DeploymentTransaction? transaction = null;

        try
        {
            registry.MarkRunning(operationId);

            var context = new OperationContext(operationId, registry);
            scope.ServiceProvider.GetRequiredService<ICurrentOperation>().Enter(context);
            transaction = scope.ServiceProvider.GetRequiredService<DeploymentTransaction>();

            // Everything the handler records - revisions, for instance - is on behalf of
            // whoever started the operation, not of the background worker.
            scope.ServiceProvider.GetRequiredService<ICurrentActor>()
                .ActAs(registry.Get(operationId)?.RequestedBy);

            var result = await InvokeHandlerAsync(scope.ServiceProvider, envelope.Command, context, linked.Token);

            await CompleteDeploymentsAsync(transaction, succeeded: true, operationId);
            registry.MarkSucceeded(operationId, result);
            logger.LogInformation("Operation {OperationId} finished.", operationId);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            await CompleteDeploymentsAsync(transaction, succeeded: false, operationId);
            registry.MarkCanceled(operationId);
            logger.LogWarning("Operation {OperationId} was aborted before it finished.", operationId);
        }
        catch (Exception ex)
        {
            await CompleteDeploymentsAsync(transaction, succeeded: false, operationId);

            // Same wording the synchronous endpoint would have produced, so the client can
            // render a queued failure exactly like an immediate one.
            var message = ExceptionMessageResolver.ToUserMessage(ex);
            registry.MarkFailed(operationId, message);
            logger.LogError(ex, "Operation {OperationId} failed: {Message}", operationId, message);
        }
    }

    /// <summary>
    /// Tells the lifecycle hooks how the deployments of the operation ended. The outcome of the
    /// operation stands either way; a stack left open is reset or retried by an operator.
    /// </summary>
    private async Task CompleteDeploymentsAsync(DeploymentTransaction? transaction, bool succeeded, Guid operationId)
    {
        if (transaction is null) return;

        try
        {
            await transaction.CompleteAsync(succeeded);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not end the deployments of operation {OperationId}.", operationId);
        }
    }

    /// <summary>
    /// Dispatches to <see cref="IOperationHandler{TCommand}"/> for the command's runtime type.
    /// The lookup is reflective because the command type is only known at runtime; it is
    /// cached, and an operation takes seconds, so the cost is irrelevant.
    /// </summary>
    private static async Task<StackDTO?> InvokeHandlerAsync(
        IServiceProvider services,
        IOperationCommand command,
        IOperationContext context,
        CancellationToken ct)
    {
        var (handlerType, method) = HandlerCache.GetOrAdd(command.GetType(), commandType =>
        {
            var type = typeof(IOperationHandler<>).MakeGenericType(commandType);
            var handleMethod = type.GetMethod(nameof(IOperationHandler<IOperationCommand>.HandleAsync))
                ?? throw new InvalidOperationException($"No handler entry point for command '{commandType.Name}'.");

            return (type, handleMethod);
        });

        var handler = services.GetService(handlerType)
            ?? throw new InvalidOperationException(
                $"No handler is registered for command '{command.GetType().Name}'.");

        Task<StackDTO?> pending;

        try
        {
            pending = (Task<StackDTO?>)method.Invoke(handler, [command, context, ct])!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // A handler that throws before its first await surfaces here wrapped. Unwrapped it
            // would reach the caller as an unrecognised exception, and the real Docker error
            // would be replaced by the generic fallback message.
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }

        return await pending;
    }

    private async Task PruneLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PruneInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                registry.Prune(DateTime.UtcNow);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>Reports progress of one running operation back into the registry.</summary>
    private sealed class OperationContext(Guid operationId, IOperationRegistry registry) : IOperationContext
    {
        public Guid OperationId => operationId;

        public void Report(string step) => registry.Report(operationId, step);

        public void Log(string stream, string text) => registry.AppendLog(operationId, stream, text);

        public void Warn(string message) => registry.AppendLog(operationId, OperationLogLine.WarningStream, message);
    }
}
