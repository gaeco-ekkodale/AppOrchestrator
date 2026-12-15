// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Abstractions.Lifecycle;

/// <summary>
/// Something that wants to take part in deploying or removing a stack.
///
/// A deployment is a transaction: <see cref="OnBeforeDeployAsync"/> runs before every
/// <c>docker compose up</c> of an operation, and once the operation is done either
/// <see cref="OnDeploySucceededAsync"/> or <see cref="OnDeployFailedAsync"/> runs with the same
/// operation id. Only hooks that took part in a before-deploy hear how it ended.
///
/// The core knows the order to run a hook in and whether its failure stops the operation.
/// Register one with <c>AddSingleton&lt;IStackLifecycleHook, …&gt;</c>; no hooks is a no-op.
/// </summary>
public interface IStackLifecycleHook
{
    /// <summary>Identifies the hook in logs and in the error a blocking failure produces.</summary>
    string Name { get; }

    /// <summary>Lower runs first. Ties are broken by name so the order is never accidental.</summary>
    int Order => 0;

    /// <summary>
    /// Runs before the stack's containers are created or started. May run more than once per
    /// operation id: a failed update starts the previous version again, and a retried operation
    /// keeps its id.
    /// </summary>
    /// <returns>
    /// <c>null</c> to stay out of this deployment. Otherwise per compose service the environment
    /// variables to set in its containers; they are never written to disk or stored. Throw
    /// <see cref="StackLifecycleBlockingException"/> to stop the deployment before anything starts.
    /// </returns>
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?> OnBeforeDeployAsync(
        StackDeployment deployment, CancellationToken ct)
        => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?>(null);

    /// <summary>The operation ended with the stack running. Failures are logged, never thrown.</summary>
    Task OnDeploySucceededAsync(StackDeployment deployment, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// The operation failed, was rolled back, or an operator reset it after an interruption.
    /// Failures are logged, never thrown.
    /// </summary>
    Task OnDeployFailedAsync(StackDeployment deployment, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Whether <see cref="OnRenewCredentialsAsync"/> does anything.</summary>
    bool RenewsCredentials => false;

    /// <summary>
    /// Renews the credentials this hook hands out in <see cref="OnBeforeDeployAsync"/>. The core
    /// redeploys the stack afterwards so its containers get them.
    /// </summary>
    Task OnRenewCredentialsAsync(StackDeployment deployment, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Runs after the stack's containers are up and its row is written.</summary>
    Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct);

    /// <summary>Runs after the stack is gone, or has left the environment named in the context.</summary>
    Task OnAfterDeleteAsync(StackLifecycleContext context, CancellationToken ct)
        => Task.CompletedTask;
}

/// <summary>
/// Thrown by a hook that considers its own failure bad enough to fail the operation.
///
/// From <see cref="IStackLifecycleHook.OnBeforeDeployAsync"/> nothing has started yet. From
/// <see cref="IStackLifecycleHook.OnAfterDeployAsync"/> the stack stays deployed: the user needs
/// to see it to fix what the hook complained about. This is a report, not a rollback.
/// </summary>
public sealed class StackLifecycleBlockingException(string hookName, string userMessage, Exception? inner = null)
    : Exception(userMessage, inner)
{
    /// <summary>The hook that refused, for the log.</summary>
    public string HookName { get; } = hookName;

    /// <summary>Already fit to show a user - the core passes it through unchanged.</summary>
    public string UserMessage { get; } = userMessage;
}
