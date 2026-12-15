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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services;
using Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;
using Microsoft.AspNetCore.DataProtection;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Operations;

public class StackDeploymentHandlerTests
{
    private readonly IStackDeploymentService _deployment = Substitute.For<IStackDeploymentService>();
    private readonly IStackRepository _stackRepository = Substitute.For<IStackRepository>();
    private readonly INetworkRepository _networkRepository = Substitute.For<INetworkRepository>();
    private readonly RecordingContext _context = new();

    [Fact]
    public async Task ProvisioningAStack_ForwardsComposeOutputIntoTheTranscript()
    {
        // The transcript is the whole point of watching a deployment, so the compose runner's
        // lines have to reach it - with their stream, so stderr can be styled differently.
        _deployment
            .When(d => d.ProvisionFromRegistryAsync(
                Arg.Any<CreateStackFromRegistryCommand>(),
                Arg.Any<IProgress<ComposeOutputLine>>(),
                Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                var progress = call.ArgAt<IProgress<ComposeOutputLine>>(1);
                progress.Report(new ComposeOutputLine("stdout", "Pulling api"));
                progress.Report(new ComposeOutputLine("stderr", "pull access denied"));
            });

        GivenStackExists();

        await RegistryHandler().HandleAsync(RegistryCommand(networkName: ""), _context, CancellationToken.None);

        Assert.Equal(
            [("stdout", "Pulling api"), ("stderr", "pull access denied")],
            _context.Lines);
    }

    [Fact]
    public async Task ABlockingHook_DoesNotUndoTheDeployment()
    {
        // The stack is deployed and its containers are up. Deleting it here - which is what
        // used to happen - destroyed both the evidence and the work, and left the user with
        // nothing to look at.
        GivenStackExists();

        var ex = await Assert.ThrowsAsync<StackLifecycleBlockingException>(() =>
            RegistryHandler(Blocking("The host refused."))
                .HandleAsync(RegistryCommand(), _context, CancellationToken.None));

        Assert.Equal("The host refused.", ex.UserMessage);
        await _deployment.DidNotReceiveWithAnyArgs().DeleteAsync(default!, default);
    }

    [Fact]
    public async Task ADeployedStack_TellsTheHooksWhereItLanded()
    {
        // A hook that has to find the stack again gets the project name the deployment
        // actually used, not whatever the request happened to say.
        var hook = new CapturingHook();
        GivenStackExists();

        await RegistryHandler(hook).HandleAsync(RegistryCommand(), _context, CancellationToken.None);

        Assert.Equal("orch-prod-my-stack", hook.Deployed?.DockerProjectName);
        Assert.Equal("prod", hook.Deployed?.NetworkName);
        Assert.Equal(StackLifecycleTrigger.Created, hook.Deployed?.Trigger);
    }

    [Fact]
    public async Task DeletingAStack_TellsTheHooksWhichEnvironmentItWasIn()
    {
        // Read before the row is gone - afterwards nothing is left to say where it lived, and
        // that is precisely what a hook needs in order to clean up after it.
        var hook = new CapturingHook();
        GivenStackExists();

        await new DeleteStackHandler(_deployment, _stackRepository, Dispatcher(hook))
            .HandleAsync(new DeleteStackCommand("orch-prod-my-stack"), _context, CancellationToken.None);

        Assert.Equal("prod", hook.Deleted?.NetworkName);
    }

    [Fact]
    public async Task ARedeploy_LeavesTheValuesAlone_UnlessAskedToCleanThem()
    {
        // Removing values is not something to do as a side effect of applying variables.
        var values = Substitute.For<IStackValuesService>();
        GivenStackExists();

        await RedeployHandler(values).HandleAsync(
            new RedeployStackCommand("orch-prod-my-stack", ForceRecreate: false),
            _context, CancellationToken.None);

        await values.DidNotReceiveWithAnyArgs().RecordAsync(default!, default, default!, default, default);
    }

    [Fact]
    public async Task AskedToClean_ItRemovesValuesThatRepeatASharedVariable_BeforeDeploying()
    {
        // Order is the behaviour: strip first, then run compose, so the containers come back
        // without the stale copies rather than one redeploy later. A value that differs from
        // the shared one is the stack's own and stays.
        var values = Substitute.For<IStackValuesService>();
        values.GetCurrentAsync(Arg.Any<Stack>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["DB_HOST"] = "db", ["DB_PORT"] = "6543", ["OWN"] = "x" });
        values.GetViewAsync(Arg.Any<Stack>(), Arg.Any<CancellationToken>())
            .Returns(new StackValuesView([], []));

        GivenStackExists();
        GivenNetworkHas(("DB_HOST", "db"), ("DB_PORT", "5432"));

        await RedeployHandler(values).HandleAsync(
            new RedeployStackCommand("orch-prod-my-stack", ForceRecreate: false,
                StripSharedVariablesFromEnv: true),
            _context, CancellationToken.None);

        await values.Received(1).RecordAsync(
            Arg.Any<Stack>(),
            StackRevisionReason.SharedVariablesRemoved,
            Arg.Is<IReadOnlyDictionary<string, string>>(v =>
                !v.ContainsKey("DB_HOST") && v["DB_PORT"] == "6543" && v["OWN"] == "x"),
            Arg.Any<string?>(),
            Arg.Any<CancellationToken>());

        Assert.Contains(_context.Lines, line => line.Text.Contains("DB_HOST"));

        Received.InOrder(() =>
        {
            values.RecordAsync(Arg.Any<Stack>(), Arg.Any<StackRevisionReason>(),
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
            _deployment.RedeployAsync("orch-prod-my-stack", false,
                Arg.Any<IProgress<ComposeOutputLine>>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task RemovingVolumes_StopsTheContainersFirst()
    {
        // Removing a volume that is still mounted fails, so the order is the behaviour.
        var docker = Substitute.For<IDockerProjectService>();
        var files = Substitute.For<IFileService>();

        await new DeleteStackVolumesHandler(docker, files)
            .HandleAsync(new DeleteStackVolumesCommand("my-stack"), _context, CancellationToken.None);

        Received.InOrder(() =>
        {
            docker.StopProjectAsync("my-stack", Arg.Any<CancellationToken>());
            files.DeleteVolumes("my-stack");
        });
    }

    [Fact]
    public async Task DeletingAStack_GoesThroughTheDeploymentService()
    {
        await new DeleteStackHandler(_deployment, _stackRepository, Dispatcher())
            .HandleAsync(new DeleteStackCommand("my-stack"), _context, CancellationToken.None);

        await _deployment.Received(1).DeleteAsync("my-stack", Arg.Any<CancellationToken>());
    }

    private ProvisionRegistryStackHandler RegistryHandler(params IStackLifecycleHook[] hooks) =>
        new(_deployment, _stackRepository, Transaction(), Dispatcher(hooks));

    private RedeployStackHandler RedeployHandler(IStackValuesService values) =>
        new(_deployment, _stackRepository, _networkRepository, values,
            new ValueProtector(new EphemeralDataProtectionProvider()), Transaction(), Dispatcher());

    private DeploymentTransaction Transaction() =>
        Deployments.Transaction(new FakeOpenDeployments(), _context).Transaction;

    private static StackLifecycleDispatcher Dispatcher(params IStackLifecycleHook[] hooks) =>
        new(hooks, Substitute.For<ILogger<StackLifecycleDispatcher>>());

    private static IStackLifecycleHook Blocking(string message)
    {
        var hook = Substitute.For<IStackLifecycleHook>();
        hook.Name.Returns("test");
        hook.OnAfterDeployAsync(Arg.Any<StackLifecycleContext>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new StackLifecycleBlockingException("test", message));
        return hook;
    }

    /// <summary>Remembers what it was told, so the assertions can be about the contents.</summary>
    private sealed class CapturingHook : IStackLifecycleHook
    {
        public string Name => "capturing";

        public StackLifecycleContext? Deployed { get; private set; }

        public StackLifecycleContext? Deleted { get; private set; }

        public Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct)
        {
            Deployed = context;
            return Task.CompletedTask;
        }

        public Task OnAfterDeleteAsync(StackLifecycleContext context, CancellationToken ct)
        {
            Deleted = context;
            return Task.CompletedTask;
        }
    }

    private void GivenNetworkHas(params (string Name, string Value)[] variables) =>
        _networkRepository.GetByNameAsync("prod", Arg.Any<CancellationToken>())
            .Returns(new Network
            {
                Name = "prod",
                EnvironmentVariables = variables
                    .Select(v => new EnvironmentVariable { Name = v.Name, Value = v.Value })
                    .ToList()
            });

    private void GivenStackExists() =>
        _stackRepository.GetAsync("orch-prod-my-stack", Arg.Any<CancellationToken>())
            .Returns(new CustomStack
            {
                StackName = "my-stack",
                DockerProjectName = "orch-prod-my-stack",
                NetworkName = "prod"
            });

    private static ProvisionRegistryStackCommand RegistryCommand(string networkName = "prod") => new(
        "orch-prod-my-stack",
        new CreateStackFromRegistryCommand(
            "my-stack", Guid.NewGuid(), "demo/pkg", "1.0.0", [], networkName));

    /// <summary>Captures what a handler reports, so the assertions can be about content.</summary>
    private sealed class RecordingContext : IOperationContext
    {
        public Guid OperationId { get; } = Guid.NewGuid();

        public List<string> Steps { get; } = [];

        public List<(string Stream, string Text)> Lines { get; } = [];

        public void Report(string step) => Steps.Add(step);

        public void Log(string stream, string text) => Lines.Add((stream, text));
    }
}
