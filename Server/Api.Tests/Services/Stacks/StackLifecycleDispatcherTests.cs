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
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

/// <summary>
/// The core's half of the lifecycle contract. It knows two things about a hook: the order to
/// run it in, and whether its failure stops the operation.
/// </summary>
public class StackLifecycleDispatcherTests
{
    private readonly RecordingContext _context = new();

    [Fact]
    public async Task NoHooks_IsANoOp()
    {
        // This is what a switched-off module looks like from here: nothing to run.
        await Dispatcher().AfterDeployAsync(
            "prod", "orch-prod-a", "a", StackLifecycleTrigger.Created, _context, default);

        Assert.Empty(_context.Steps);
        Assert.Empty(_context.Lines);
    }

    [Fact]
    public async Task HooksRun_InOrderThenByName()
    {
        // Ties broken by name so two hooks at the same order never run in load order, which
        // depends on registration and would change under refactoring.
        var ran = new List<string>();

        await Dispatcher(
                new FakeHook("zebra", order: 0, onDeploy: () => ran.Add("zebra")),
                new FakeHook("alpha", order: 5, onDeploy: () => ran.Add("alpha")),
                new FakeHook("beta", order: 0, onDeploy: () => ran.Add("beta")))
            .AfterDeployAsync("prod", "orch-prod-a", "a", StackLifecycleTrigger.Created, _context, default);

        Assert.Equal(["beta", "zebra", "alpha"], ran);
    }

    [Fact]
    public async Task AFailingHook_DoesNotStopTheRest()
    {
        // A webhook that times out must not cost the next hook its turn.
        var ran = false;

        await Dispatcher(
                new FakeHook("noisy", onDeploy: () => throw new HttpRequestException("nope")),
                new FakeHook("quiet", onDeploy: () => ran = true))
            .AfterDeployAsync("prod", "orch-prod-a", "a", StackLifecycleTrigger.Created, _context, default);

        Assert.True(ran);
        Assert.Contains(_context.Lines, line => line.Text.Contains("noisy: nope"));
    }

    [Fact]
    public async Task ABlockingHook_StopsTheChain_AndKeepsItsWording()
    {
        // The later hook would be acting on a state the first one just called broken, and the
        // message is already phrased for the user - the core must not restate it.
        var ran = false;

        var dispatcher = Dispatcher(
            new FakeHook("first", onDeploy: () =>
                throw new StackLifecycleBlockingException("first", "The host refused.")),
            new FakeHook("second", onDeploy: () => ran = true));

        var ex = await Assert.ThrowsAsync<StackLifecycleBlockingException>(() =>
            dispatcher.AfterDeployAsync(
                "prod", "orch-prod-a", "a", StackLifecycleTrigger.Created, _context, default));

        Assert.Equal("The host refused.", ex.UserMessage);
        Assert.False(ran);
    }

    [Fact]
    public async Task ACancellation_IsNotAHookFailure()
    {
        // Swallowing it would let the rest of the chain run against a shutting-down host.
        var ran = false;

        var dispatcher = Dispatcher(
            new FakeHook("first", onDeploy: () => throw new OperationCanceledException()),
            new FakeHook("second", onDeploy: () => ran = true));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            dispatcher.AfterDeployAsync(
                "prod", "orch-prod-a", "a", StackLifecycleTrigger.Created, _context, default));

        Assert.False(ran);
    }

    [Fact]
    public async Task ADeletion_ReachesTheDeleteHook_NotTheDeployOne()
    {
        var hook = new FakeHook("watcher");

        await Dispatcher(hook).AfterDeleteAsync("prod", "orch-prod-a", "a", _context, default);

        Assert.Equal(StackLifecycleTrigger.Deleted, hook.DeleteContext?.Trigger);
        Assert.Null(hook.DeployContext);
    }

    [Fact]
    public async Task AStackWithoutAnEnvironment_StillReachesTheHooks()
    {
        // Whether an empty network means anything is the hook's call: the plugin host has
        // nowhere to look, a webhook still wants to fire.
        var hook = new FakeHook("watcher");

        await Dispatcher(hook).AfterDeployAsync(
            null, "orch-a", "a", StackLifecycleTrigger.Created, _context, default);

        Assert.Equal(string.Empty, hook.DeployContext?.NetworkName);
    }

    private static StackLifecycleDispatcher Dispatcher(params IStackLifecycleHook[] hooks) =>
        new(hooks, Substitute.For<ILogger<StackLifecycleDispatcher>>());

    private sealed class FakeHook(string name, int order = 0, Action? onDeploy = null)
        : IStackLifecycleHook
    {
        public string Name => name;

        public int Order => order;

        public StackLifecycleContext? DeployContext { get; private set; }

        public StackLifecycleContext? DeleteContext { get; private set; }

        public Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct)
        {
            DeployContext = context;
            onDeploy?.Invoke();
            return Task.CompletedTask;
        }

        public Task OnAfterDeleteAsync(StackLifecycleContext context, CancellationToken ct)
        {
            DeleteContext = context;
            return Task.CompletedTask;
        }
    }

    /// <summary>Captures what the dispatcher reports, so assertions can be about content.</summary>
    private sealed class RecordingContext : IOperationContext
    {
        public Guid OperationId { get; } = Guid.NewGuid();

        public List<string> Steps { get; } = [];

        public List<(string Stream, string Text)> Lines { get; } = [];

        public void Report(string step) => Steps.Add(step);

        public void Log(string stream, string text) => Lines.Add((stream, text));
    }
}
