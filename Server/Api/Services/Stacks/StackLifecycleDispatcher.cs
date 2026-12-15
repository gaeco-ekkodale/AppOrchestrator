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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <summary>
/// Runs whatever wants to know that a stack changed, and decides what a failure means.
///
/// Sequential, not parallel: hooks talk to the same outside world the deployment just changed,
/// and the order they were given is the order they were meant to run in. With no hooks
/// registered this does nothing at all - which is exactly how a module is switched off.
/// </summary>
public sealed class StackLifecycleDispatcher(
    IEnumerable<IStackLifecycleHook> hooks,
    ILogger<StackLifecycleDispatcher> logger)
{
    private readonly IReadOnlyList<IStackLifecycleHook> _hooks =
        hooks.OrderBy(h => h.Order).ThenBy(h => h.Name, StringComparer.Ordinal).ToList();

    public bool HasHooks => _hooks.Count > 0;

    public bool CanRenewCredentials => _hooks.Any(h => h.RenewsCredentials);

    /// <summary>
    /// Asks every hook for the variables of the stack's services. A blocking failure stops the
    /// deployment; any other failure is logged and the hook counts as not taking part.
    /// </summary>
    /// <returns>The merged variables per service, and the names of the hooks that took part.</returns>
    public async Task<(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Variables, IReadOnlyList<string> Hooks)>
        BeforeDeployAsync(StackDeployment deployment, CancellationToken ct)
    {
        var variables = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var participants = new List<string>();

        foreach (var hook in _hooks)
        {
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? result;
            try
            {
                result = await hook.OnBeforeDeployAsync(deployment, ct);
            }
            catch (StackLifecycleBlockingException ex)
            {
                logger.LogWarning(ex, "Lifecycle hook {Hook} blocked the deployment of {Project}.",
                    hook.Name, deployment.DockerProjectName);
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Lifecycle hook {Hook} failed before the deployment of {Project}.",
                    hook.Name, deployment.DockerProjectName);
                deployment.Reporter.Log("stderr", $"{hook.Name}: {ex.Message}");
                continue;
            }

            if (result is null)
                continue;

            participants.Add(hook.Name);

            // A later hook wins for the same variable of the same service.
            foreach (var (service, values) in result)
            {
                var merged = variables.TryGetValue(service, out var existing)
                    ? new Dictionary<string, string>(existing, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, value) in values)
                    merged[name] = value;
                variables[service] = merged;
            }
        }

        return (variables, participants);
    }

    /// <summary>Tells the hooks that took part that the stack runs. Never throws.</summary>
    /// <param name="participants">Hook names; <c>null</c> means all.</param>
    public Task DeploySucceededAsync(StackDeployment deployment, IReadOnlyCollection<string>? participants)
        => EndAsync((hook, ct) => hook.OnDeploySucceededAsync(deployment, ct), deployment, participants, "success");

    /// <summary>Tells the hooks that took part that the deployment failed or was reset. Never throws.</summary>
    /// <param name="participants">Hook names; <c>null</c> means all.</param>
    public Task DeployFailedAsync(StackDeployment deployment, IReadOnlyCollection<string>? participants)
        => EndAsync((hook, ct) => hook.OnDeployFailedAsync(deployment, ct), deployment, participants, "failure");

    /// <summary>Asks every hook that hands out credentials for new ones. Any failure stops the operation.</summary>
    public async Task RenewCredentialsAsync(StackDeployment deployment, CancellationToken ct)
    {
        foreach (var hook in _hooks.Where(h => h.RenewsCredentials))
            await hook.OnRenewCredentialsAsync(deployment, ct);
    }

    public Task AfterDeployAsync(
        string? networkName, string projectName, string stackName,
        StackLifecycleTrigger trigger, IOperationContext context, CancellationToken ct,
        string? packageId = null)
        => RunAsync(
            (hook, ctx) => hook.OnAfterDeployAsync(ctx, ct),
            new StackLifecycleContext(projectName, stackName, networkName ?? string.Empty, trigger,
                new OperationContextReporter(context), packageId));

    public Task AfterDeleteAsync(
        string? networkName, string projectName, string stackName,
        IOperationContext context, CancellationToken ct, string? packageId = null)
        => RunAsync(
            (hook, ctx) => hook.OnAfterDeleteAsync(ctx, ct),
            new StackLifecycleContext(projectName, stackName, networkName ?? string.Empty,
                StackLifecycleTrigger.Deleted, new OperationContextReporter(context), packageId));

    private async Task RunAsync(
        Func<IStackLifecycleHook, StackLifecycleContext, Task> invoke, StackLifecycleContext lifecycleContext)
    {
        foreach (var hook in _hooks)
        {
            try
            {
                await invoke(hook, lifecycleContext);
            }
            catch (StackLifecycleBlockingException ex)
            {
                // The hook has already judged this worth failing over, and phrased it for the
                // user. Stop here: a later hook would be acting on a state this one just called
                // broken.
                logger.LogWarning(ex, "Lifecycle hook {Hook} blocked {Trigger} of {Project}.",
                    hook.Name, lifecycleContext.Trigger, lifecycleContext.DockerProjectName);
                throw;
            }
            catch (OperationCanceledException)
            {
                // Someone cancelled the operation. That is not the hook failing, and swallowing
                // it here would let the rest of the chain run against a shutting-down host.
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Lifecycle hook {Hook} failed during {Trigger} of {Project}.",
                    hook.Name, lifecycleContext.Trigger, lifecycleContext.DockerProjectName);
                lifecycleContext.Reporter.Log("stderr", $"{hook.Name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Runs on the way out of an operation, also after a cancellation, so it uses no token and
    /// swallows every failure.
    /// </summary>
    private async Task EndAsync(
        Func<IStackLifecycleHook, CancellationToken, Task> invoke, StackDeployment deployment,
        IReadOnlyCollection<string>? participants, string outcome)
    {
        foreach (var hook in _hooks.Where(h => participants is null || participants.Contains(h.Name)))
        {
            try
            {
                await invoke(hook, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Lifecycle hook {Hook} failed on the {Outcome} of {Project}.",
                    hook.Name, outcome, deployment.DockerProjectName);
                deployment.Reporter.Log("stderr", $"{hook.Name}: {ex.Message}");
            }
        }
    }

    /// <summary>Lets a hook write into the operation transcript without knowing what one is.</summary>
    public sealed class OperationContextReporter(IOperationContext? context) : IStackLifecycleReporter
    {
        public void Report(string step) => context?.Report(step);

        public void Log(string stream, string text) => context?.Log(stream, text);

        public void Warn(string message) => context?.Warn(message);
    }
}
