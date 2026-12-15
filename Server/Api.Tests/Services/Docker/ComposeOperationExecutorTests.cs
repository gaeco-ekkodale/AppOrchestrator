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
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Services.Storage;
using Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Docker.DotNet;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Docker;

public class ComposeOperationExecutorTests : IDisposable
{
    private const string Secret = "s3cr3t-never-on-disk";

    private const string ResolvedCompose = """
        {
          "name": "orch-prod-usecase",
          "services": {
            "usecase-server": { "image": "usecase:1", "labels": { "app.client": "core-use-case", "app.client.kafka": "true", "traefik.enable": "true" } },
            "usecase-client": { "image": "usecase-ui:1", "labels": { "app.client": "core-use-case", "app.mfe.route": "/usecase" } },
            "usecase-db": { "image": "postgres:18" }
          }
        }
        """;

    private readonly string _workspace = Directory.CreateTempSubdirectory("orch-executor-tests").FullName;
    private readonly IDockerComposeCommandRunner _runner = Substitute.For<IDockerComposeCommandRunner>();
    private readonly IComposeEnvironmentBuilder _envBuilder = Substitute.For<IComposeEnvironmentBuilder>();
    private readonly IStackRepository _stacks = Substitute.For<IStackRepository>();
    private readonly FakeOpenDeployments _openDeployments = new();
    private readonly RecordingOperationContext _context = new();

    private Dictionary<string, string>? _upEnvironment;
    private IReadOnlyList<string>? _upFiles;
    private string? _overrideAtUp;

    public ComposeOperationExecutorTests()
    {
        _envBuilder.BuildAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => new Dictionary<string, string> { ["STACK_NAME"] = "orch-prod-usecase" });
        _stacks.GetAsync("orch-prod-usecase", Arg.Any<CancellationToken>()).Returns(Deployments.Stack());
        _runner.RunComposeConfigAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>())
            .Returns(new DockerComposeCommandResult(0, ResolvedCompose, "", "docker compose config"));
        _runner.RunComposeUpAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(),
                Arg.Any<ComposeRecreate>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<TimeSpan?>(),
                Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _upEnvironment = call.ArgAt<Dictionary<string, string>>(2);
                _upFiles = call.ArgAt<IReadOnlyList<string>?>(4);
                var overridePath = Path.Combine(_workspace, ComposeOverride.FileName);
                _overrideAtUp = File.Exists(overridePath) ? File.ReadAllText(overridePath) : null;
                return new DockerComposeCommandResult(0, "", "", "docker compose up -d");
            });
    }

    public void Dispose() => Directory.Delete(_workspace, recursive: true);

    [Fact]
    public async Task ExecuteUpAsync_CarriesEverythingDockerSaid_WhenComposeFails()
    {
        _runner.RunComposeUpAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(),
                Arg.Any<ComposeRecreate>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<TimeSpan?>(),
                Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .Returns(new DockerComposeCommandResult(
                17, "pulling nginx...", "port is already allocated", "docker compose -p orch-demo up -d"));

        var ex = await Assert.ThrowsAsync<DockerOperationException>(() =>
            Executor().ExecuteUpAsync(_workspace, "orch-demo", "shared-net", "up -d"));

        // Every one of these used to be discarded at the throw site.
        Assert.Equal("port is already allocated", ex.DockerOutput);
        Assert.Equal("pulling nginx...", ex.Stdout);
        Assert.Equal(17, ex.ExitCode);
        Assert.Equal("docker compose -p orch-demo up -d", ex.Command);
    }

    [Fact]
    public async Task WithoutHooks_ComposeRunsThePlainFile_AndAsksNothing()
    {
        await File.WriteAllTextAsync(Path.Combine(_workspace, ComposeOverride.FileName), "left over",
            TestContext.Current.CancellationToken);

        await Executor().ExecuteUpAsync(_workspace, "orch-prod-usecase", "prod", "up -d");

        Assert.Null(_upFiles);
        Assert.False(File.Exists(Path.Combine(_workspace, ComposeOverride.FileName)));
        await _runner.DidNotReceiveWithAnyArgs().RunComposeConfigAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task HookVariables_ReachTheContainers_ThroughTheEnvironment_NeverThroughAFile()
    {
        var hook = new RecordingHook(prepare: _ => Variables(("usecase-server", "KEYCLOAK_CLIENT_SECRET", Secret)));

        await Executor(hook).ExecuteUpAsync(_workspace, "orch-prod-usecase", "prod", "up -d");

        Assert.Equal(["docker-compose.yml", ComposeOverride.FileName], _upFiles);
        Assert.NotNull(_overrideAtUp);
        Assert.Contains("KEYCLOAK_CLIENT_SECRET: ${ORCHESTRATOR_HOOK_1}", _overrideAtUp);
        Assert.Equal(Secret, _upEnvironment!["ORCHESTRATOR_HOOK_1"]);

        Assert.DoesNotContain(Secret, _overrideAtUp);
        foreach (var file in Directory.EnumerateFiles(_workspace, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain(Secret, await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheHookSeesEveryService_WithItsResolvedLabels()
    {
        var hook = new RecordingHook();

        await Executor(hook).ExecuteUpAsync(_workspace, "orch-prod-usecase", "prod", "up -d");

        var deployment = hook.Calls.Single().Deployment;
        Assert.Equal(_context.OperationId, deployment.OperationId);
        Assert.Equal("usecase", deployment.PackageId);
        Assert.Equal(["usecase-client", "usecase-db", "usecase-server"], deployment.Services.Keys.Order());
        Assert.Equal("/usecase", deployment.Services["usecase-client"]["app.mfe.route"]);
        Assert.Empty(deployment.Services["usecase-db"]);
    }

    [Fact]
    public async Task VariablesForAServiceComposeDoesNotKnow_AreLeftOut()
    {
        var hook = new RecordingHook(prepare: _ => Variables(("removed-service", "A", "1")));

        await Executor(hook).ExecuteUpAsync(_workspace, "orch-prod-usecase", "prod", "up -d");

        Assert.Null(_upFiles);
        Assert.DoesNotContain("ORCHESTRATOR_HOOK_1", _upEnvironment!.Keys);
    }

    [Fact]
    public async Task ABlockingHook_StopsTheDeployment_BeforeAnythingStarts()
    {
        var ex = await Assert.ThrowsAsync<StackLifecycleBlockingException>(() =>
            Executor(new BlockingHook()).ExecuteUpAsync(_workspace, "orch-prod-usecase", "prod", "up -d"));

        Assert.Equal("Invalid label app.client.role.x.", ex.UserMessage);
        await _runner.DidNotReceiveWithAnyArgs().RunComposeUpAsync(default!, default!, default!);
    }

    [Fact]
    public async Task AStart_StartsWhatExists_WithoutAskingTheHooks()
    {
        // Containers keep the values of their last deployment; a start needs no platform host.
        var hook = new RecordingHook();

        await Executor(hook).ExecuteStartAsync(_workspace, "orch-prod-usecase", "prod", TestContext.Current.CancellationToken);

        Assert.Empty(hook.Calls);
        await _runner.Received(1).RunComposeUpAsync(
            _workspace, "orch-prod-usecase", Arg.Any<Dictionary<string, string>>(), ComposeRecreate.Never,
            null, Arg.Any<TimeSpan?>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void AnInvalidVariableName_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ComposeOverride.Build(Variables(("svc", "NOT VALID", "x")), ["svc"]));
    }

    private ComposeOperationExecutor Executor(params IStackLifecycleHook[] hooks)
    {
        var (transaction, _) = Deployments.Transaction(_openDeployments, _context, hooks);
        var fileService = new FileService(
            Substitute.For<IDockerClient>(), Substitute.For<ILogger<FileService>>(),
            Options.Create(new OrchestratorOptions { RootPath = _workspace }));

        return new ComposeOperationExecutor(
            _envBuilder, _runner, _stacks, Substitute.For<INetworkRepository>(),
            transaction, fileService, Substitute.For<ILogger<ComposeOperationExecutor>>());
    }

    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Variables(
        params (string Service, string Name, string Value)[] values)
        => values.GroupBy(v => v.Service).ToDictionary(
            g => g.Key,
            g => (IReadOnlyDictionary<string, string>)g.ToDictionary(v => v.Name, v => v.Value));

    private sealed class BlockingHook : IStackLifecycleHook
    {
        public string Name => "blocker";

        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?> OnBeforeDeployAsync(
            StackDeployment deployment, CancellationToken ct)
            => throw new StackLifecycleBlockingException(Name, "Invalid label app.client.role.x.");

        public Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct) => Task.CompletedTask;
    }
}
