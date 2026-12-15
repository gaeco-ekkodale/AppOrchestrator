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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Blueprints;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Blueprints;

/// <summary>A blueprint is planned against what runs, and applied all or nothing.</summary>
public class BlueprintTests
{
    private const string Registry = "https://registry.example";

    private static readonly AppRegistry MainRegistry = new() { Name = "main", BaseUrl = Registry + "/" };

    private readonly IProjectRepository _projects = Substitute.For<IProjectRepository>();
    private readonly INetworkRepository _networks = Substitute.For<INetworkRepository>();
    private readonly IStackRepository _stacks = Substitute.For<IStackRepository>();
    private readonly IAppRegistryRepository _registries = Substitute.For<IAppRegistryRepository>();
    private readonly IStackValuesService _values = Substitute.For<IStackValuesService>();
    private readonly IVersionRulesCheck _rules = Substitute.For<IVersionRulesCheck>();
    private readonly IValuesCompletenessCheck _completeness = Substitute.For<IValuesCompletenessCheck>();

    private readonly RegistryStack _db = new()
    {
        Id = Guid.NewGuid(), StackName = "db", DockerProjectName = "orch-prod-db", NetworkName = "prod",
        PackageId = "postgres-pkg", PackageVersion = "1.0.0", AppRegistry = MainRegistry, BlueprintProject = "shop"
    };

    private readonly RegistryStack _cache = new()
    {
        Id = Guid.NewGuid(), StackName = "cache", DockerProjectName = "orch-prod-cache", NetworkName = "prod",
        PackageId = "cache-pkg", PackageVersion = "2.0.0", AppRegistry = MainRegistry, BlueprintProject = "shop"
    };

    public BlueprintTests()
    {
        _networks.GetByNameAsync("prod", Arg.Any<CancellationToken>()).Returns(new Network { Name = "prod" });
        _registries.ListAsync(Arg.Any<CancellationToken>()).Returns([MainRegistry]);
        _stacks.GetAsync("orch-prod-db", Arg.Any<CancellationToken>()).Returns(_db);
        _stacks.GetAsync("orch-prod-cache", Arg.Any<CancellationToken>()).Returns(_cache);
        _stacks.ListAsync(Arg.Any<CancellationToken>()).Returns([_db, _cache]);
        _rules.FindViolationAsync(Arg.Any<Network>(), Arg.Any<AppRegistry>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        _values.GetCurrentAsync(Arg.Any<Stack>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string> { ["LOG"] = "info" });
        _completeness.CheckAsync(Arg.Any<AppRegistry>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(ValuesCheckResult.None);
        _completeness.CheckAsync(Arg.Any<Stack>(), Arg.Any<string?>(),
            Arg.Any<IReadOnlyDictionary<string, string>?>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(ValuesCheckResult.None);
    }

    [Fact]
    public void Format_ReadsStepsAndTheOldFlatList()
    {
        var v2 = BlueprintFormat.Parse(Yaml(("db", "1.0.0", null), ("api", "3.0.0", null)));
        var v1 = BlueprintFormat.Parse($"project:\n  name: shop\n  network: prod\n  apps:\n    - {{ registryUrl: {Registry}, packageId: a, version: 1.0.0 }}\n");

        Assert.Equal(2, v2.Steps.Count);
        Assert.Single(v1.Steps);
        Assert.Equal("a", v1.Apps.Single().EffectiveStackName);
        Assert.Equal(v2.Apps.Select(a => a.Version), BlueprintFormat.Parse(BlueprintFormat.Write(v2)).Apps.Select(a => a.Version));
    }

    [Theory]
    [InlineData("project:\n  network: prod\n  apps: []\n", "project.name")]
    [InlineData("nothing: here\n", "'project'")]
    [InlineData("project:\n  name: shop\n  network: prod\n  apps:\n    - { packageId: a, version: 1 }\n", "registryUrl")]
    public void Format_NamesWhatIsMissing(string yaml, string expected)
        => Assert.Contains(expected, Assert.Throws<FormatException>(() => BlueprintFormat.Parse(yaml)).Message);

    [Fact]
    public void Format_RefusesTheSameStackTwice()
        => Assert.Throws<FormatException>(() => BlueprintFormat.Parse(Yaml(("db", "1.0.0", null), ("db", "1.0.1", null))));

    [Fact]
    public async Task Plan_InstallsWhatIsMissing_UpdatesWhatDiffers_AndLeavesTheRest()
    {
        var plan = await Planner().PlanAsync("shop", BlueprintFormat.Parse(
            Yaml(("db", "1.0.0", null), ("cache", "2.1.0", null), ("api", "3.0.0", null))), new Dictionary<string, Dictionary<string, string>>(), Ct);

        Assert.True(plan.CanRun);
        Assert.Equal(BlueprintAction.Unchanged, plan.Apps.Single(a => a.StackName == "db").Action);
        Assert.Equal(BlueprintAction.Update, plan.Apps.Single(a => a.StackName == "cache").Action);
        Assert.Equal(BlueprintAction.Install, plan.Apps.Single(a => a.StackName == "api").Action);
        Assert.Empty(plan.NotInBlueprint);
    }

    [Fact]
    public async Task Plan_AValueChange_IsAnUpdateToo_AndAStackLeftOutIsReported()
    {
        var plan = await Planner().PlanAsync("shop", BlueprintFormat.Parse(
                "project:\n  name: shop\n  network: prod\n  steps:\n    - apps:\n" +
                $"        - {{ registryUrl: {Registry}, packageId: postgres-pkg, version: 1.0.0, stackName: db, env: {{ LOG: debug }} }}\n"),
            new Dictionary<string, Dictionary<string, string>>(), Ct);

        var db = plan.Apps.Single();
        Assert.Equal(BlueprintAction.Update, db.Action);
        Assert.True(db.ValuesChange);
        Assert.Equal(["orch-prod-cache"], plan.NotInBlueprint);
    }

    [Fact]
    public async Task Plan_NamesEveryProblem_BeforeAnythingRuns()
    {
        _cache.BlueprintProject = "other";
        _rules.FindViolationAsync(Arg.Any<Network>(), Arg.Any<AppRegistry>(), "api-pkg", Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns("Version '3.0.0-dev' is a pre-release.");

        var plan = await Planner().PlanAsync("shop", BlueprintFormat.Parse(
            "project:\n  name: shop\n  network: prod\n  steps:\n    - apps:\n" +
            $"        - {{ registryUrl: {Registry}, packageId: cache-pkg, version: 2.1.0, stackName: cache }}\n" +
            $"        - {{ registryUrl: {Registry}, packageId: api-pkg, version: 3.0.0-dev, stackName: api }}\n" +
            "        - { registryUrl: https://unknown.example, packageId: x, version: 1.0.0 }\n"),
            new Dictionary<string, Dictionary<string, string>>(), Ct);

        Assert.False(plan.CanRun);
        Assert.Contains("belongs to project 'other'", plan.Apps.Single(a => a.StackName == "cache").Problems.Single());
        Assert.Contains("pre-release", plan.Apps.Single(a => a.StackName == "api").Problems.Single());
        Assert.Contains("not registered", plan.Apps.Single(a => a.StackName == "x").Problems.Single());
    }

    [Fact]
    public async Task Run_BacksUpEveryChangingStackFirst_ThenAppliesStepByStep_ThenOwnsTheStacks()
    {
        var harness = new RunHarness(_stacks, _projects);
        var plan = await PlanThreeAsync();

        var run = await harness.Runner.RunAsync(plan, "yaml", prune: false, harness.Context, Ct);

        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(["backup orch-prod-cache", "update orch-prod-cache", "install orch-prod-api"], harness.Calls);
        Assert.Equal("shop", _cache.BlueprintProject);
        await _projects.Received(1).SaveAsync(Arg.Is<Project>(p => p.Name == "shop" && p.Blueprint == "yaml"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_WhenStepTwoFails_StepOneIsRestoredWithItsData_AndTheNewStackRemoved()
    {
        var harness = new RunHarness(_stacks, _projects);
        harness.Deployment.ProvisionFromRegistryAsync(Arg.Any<CreateStackFromRegistryCommand>(),
                Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DockerOperationException("orch-prod-api", "up", "boom"));
        var plan = await PlanThreeAsync();

        await Assert.ThrowsAsync<DockerOperationException>(() => harness.Runner.RunAsync(plan, "yaml", false, harness.Context, Ct));

        await harness.RestoreAsNew.Received(1).RemoveAsync("orch-prod-api");
        await harness.Backups.Received(1).RestoreInPlaceAsync(_cache, harness.CacheBackup, RestoreMode.Full, null, Arg.Any<CancellationToken>());
        await harness.Runs.Received(1).UpdateAsync(Arg.Is<BlueprintRun>(r => r.Status == "RolledBack"), Arg.Any<CancellationToken>());
        await _projects.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task Run_WhenTheRollbackItselfFails_SaysSo_AndKeepsTheBackups()
    {
        var harness = new RunHarness(_stacks, _projects);
        harness.Deployment.ProvisionFromRegistryAsync(Arg.Any<CreateStackFromRegistryCommand>(),
                Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DockerOperationException("orch-prod-api", "up", "boom"));
        harness.Backups.RestoreInPlaceAsync(_cache, Arg.Any<BackupManifest>(), RestoreMode.Full, null, Arg.Any<CancellationToken>())
            .ThrowsAsync(new IOException("disk"));
        var plan = await PlanThreeAsync();

        await Assert.ThrowsAsync<DockerOperationException>(() => harness.Runner.RunAsync(plan, "yaml", false, harness.Context, Ct));

        await harness.Runs.Received(1).UpdateAsync(Arg.Is<BlueprintRun>(r => r.Status == "RollbackFailed"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Prune_RemovesWhatTheBlueprintLeftOut_AfterABackup_ButNotAProtectedStack()
    {
        var old = new RegistryStack
        {
            Id = Guid.NewGuid(), StackName = "old", DockerProjectName = "orch-prod-old", NetworkName = "prod",
            PackageId = "old-pkg", PackageVersion = "1.0.0", AppRegistry = MainRegistry, BlueprintProject = "shop"
        };
        _cache.IsProtected = true;
        _stacks.ListAsync(Arg.Any<CancellationToken>()).Returns([_db, _cache, old]);
        _stacks.GetAsync("orch-prod-old", Arg.Any<CancellationToken>()).Returns(old);
        var harness = new RunHarness(_stacks, _projects);
        var plan = await Planner().PlanAsync("shop", BlueprintFormat.Parse(Yaml(("db", "1.0.0", null))),
            new Dictionary<string, Dictionary<string, string>>(), Ct);

        var run = await harness.Runner.RunAsync(plan, "yaml", prune: true, harness.Context, Ct);

        Assert.Equal("Succeeded", run.Status);
        Assert.Equal(["backup orch-prod-old"], harness.Calls);
        await harness.Deployment.Received(1).DeleteAsync("orch-prod-old", Arg.Any<CancellationToken>());
        await harness.Deployment.DidNotReceive().DeleteAsync("orch-prod-cache", Arg.Any<CancellationToken>());
    }

    private Task<BlueprintPlan> PlanThreeAsync() => Planner().PlanAsync("shop", BlueprintFormat.Parse(
        "project:\n  name: shop\n  network: prod\n  steps:\n" +
        $"    - apps:\n        - {{ registryUrl: {Registry}, packageId: postgres-pkg, version: 1.0.0, stackName: db }}\n" +
        $"        - {{ registryUrl: {Registry}, packageId: cache-pkg, version: 2.1.0, stackName: cache }}\n" +
        $"    - apps:\n        - {{ registryUrl: {Registry}, packageId: api-pkg, version: 3.0.0, stackName: api }}\n"),
        new Dictionary<string, Dictionary<string, string>>(), Ct);

    private BlueprintPlanner Planner() => new(_projects, _networks, _stacks, _registries, _values, _rules, _completeness);

    private static string Yaml(params (string Stack, string Version, string? Env)[] steps)
        => "project:\n  name: shop\n  network: prod\n  steps:\n" + string.Concat(steps.Select(s =>
            $"    - apps:\n        - {{ registryUrl: {Registry}, packageId: {s.Stack}-pkg, version: {s.Version}, stackName: {s.Stack} }}\n"))
            .Replace("db-pkg", "postgres-pkg");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The runner with its collaborators, recording the order of what it does.</summary>
    private sealed class RunHarness
    {
        public readonly List<string> Calls = [];
        public readonly IStackBackups Backups = Substitute.For<IStackBackups>();
        public readonly IRestoreAsNew RestoreAsNew = Substitute.For<IRestoreAsNew>();
        public readonly IStackDeploymentService Deployment = Substitute.For<IStackDeploymentService>();
        public readonly IBlueprintRunRepository Runs = Substitute.For<IBlueprintRunRepository>();
        public readonly IOperationContext Context = Substitute.For<IOperationContext>();
        public readonly BackupManifest CacheBackup = BackupTestData.Manifest("orch-prod-cache", BackupReason.BeforeUpdate);
        public readonly BlueprintRunner Runner;

        public RunHarness(IStackRepository stacks, IProjectRepository projects)
        {
            Backups.CaptureAsync(Arg.Any<Stack>(), BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, null, Arg.Any<CancellationToken>())
                .Returns(call => { Calls.Add("backup " + call.Arg<Stack>().DockerProjectName); return CacheBackup; });
            Deployment.UpdateAsync(Arg.Any<UpdateStackCommand>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    var command = call.Arg<UpdateStackCommand>();
                    Calls.Add("update " + command.ProjectName);
                    return stacks.GetAsync(command.ProjectName, default).Result!;
                });
            Deployment.When(d => d.ProvisionFromRegistryAsync(Arg.Any<CreateStackFromRegistryCommand>(),
                    Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>()))
                .Do(call => Calls.Add("install orch-prod-" + call.Arg<CreateStackFromRegistryCommand>().StackName));

            var services = new ServiceCollection()
                .AddSingleton(Deployment)
                .AddScoped<ICurrentActor>(_ => Substitute.For<ICurrentActor>())
                .AddScoped<ICurrentOperation, CurrentOperation>()
                .AddScoped(_ => new StackLifecycleDispatcher([], Substitute.For<ILogger<StackLifecycleDispatcher>>()))
                .BuildServiceProvider();

            Runner = new BlueprintRunner(
                services.GetRequiredService<IServiceScopeFactory>(), Backups, RestoreAsNew, stacks, projects, Runs,
                Substitute.For<IDockerProjectService>(), Substitute.For<IComposeOperationExecutor>(),
                Substitute.For<IFileService>(), Substitute.For<ICurrentActor>(), new CurrentOperation(),
                Substitute.For<ILogger<BlueprintRunner>>());
        }
    }
}
