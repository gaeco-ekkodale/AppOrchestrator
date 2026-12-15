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
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Storage;
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Backups;

/// <summary>An environment is backed up at one moment, and restored all or nothing.</summary>
public sealed class EnvironmentBackupsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "orch-env", Guid.NewGuid().ToString("N"));
    private readonly InMemoryStacks _stacks = new();
    private readonly InMemoryNetworks _networks = new();
    private readonly IStackValuesService _values = Substitute.For<IStackValuesService>();
    private readonly IDockerProjectService _docker = Substitute.For<IDockerProjectService>();
    private readonly IDockerNetworkService _dockerNetworks = Substitute.For<IDockerNetworkService>();
    private readonly IComposeOperationExecutor _compose = Substitute.For<IComposeOperationExecutor>();
    private readonly ValueProtector _protector = new(new EphemeralDataProtectionProvider());
    private readonly FileService _files;
    private readonly BackupStore _store;
    private readonly StackBackups _backups;
    private readonly EnvironmentBackups _sut;

    public EnvironmentBackupsTests()
    {
        var options = Options.Create(new OrchestratorOptions
        {
            RootPath = Path.Combine(_root, "orchestrator"),
            BackupRoot = Path.Combine(_root, "backups")
        });

        _files = new FileService(null!, Substitute.For<ILogger<FileService>>(), options);
        _store = new BackupStore(options, Substitute.For<ILogger<BackupStore>>());
        _backups = new StackBackups(_store, new TarArchiver(Substitute.For<ILogger<TarArchiver>>()), _files, _values,
            _stacks, _docker, Substitute.For<ICurrentActor>(), Substitute.For<ILogger<StackBackups>>());
        var restoreAsNew = new RestoreAsNew(_store, _backups, _stacks, _networks, Substitute.For<IAppRegistryRepository>(),
            _files, _compose, _docker, Substitute.For<ILogger<RestoreAsNew>>());
        _sut = new EnvironmentBackups(_store, _backups, restoreAsNew, _stacks, _networks, _docker, _dockerNetworks,
            _compose, _files, _protector, Substitute.For<ICurrentActor>(), Substitute.For<ILogger<EnvironmentBackups>>());

        _networks.Items.Add(new Network
        {
            Name = "prod",
            EnvironmentVariables =
            [
                new EnvironmentVariable { Name = "DOMAIN", Value = "prod.example" },
                new EnvironmentVariable { Name = "DB_ROOT", Value = _protector.Protect("root-pw"), IsSecret = true }
            ]
        });

        AddStack("broker", "prod", "messages v1", DateTime.UtcNow.AddMinutes(-2));
        AddStack("db", "prod", "rows v1", DateTime.UtcNow.AddMinutes(-1));

        _values.GetViewAsync(Arg.Any<Stack>(), Arg.Any<CancellationToken>()).Returns(new StackValuesView([], []));
        _values.ListAsync(Arg.Any<Stack>(), Arg.Any<CancellationToken>()).Returns([]);
        _docker.GetAllProjectStatesAsync(Arg.Any<CancellationToken>()).Returns(StackTestData.Snapshot(
            ("orch-prod-broker", StackTestData.AllRunning(1)),
            ("orch-prod-db", StackTestData.AllStopped(1))));
    }

    [Fact]
    public async Task Capture_StopsEverythingFirst_AndStartsOnlyWhatWasRunning()
    {
        var calls = new List<string>();
        _docker.When(d => d.StopProjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c => calls.Add("stop " + c.Arg<string>()));
        _docker.When(d => d.StartProjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(c => calls.Add("start " + c.Arg<string>()));

        var set = await _sut.CaptureAsync("prod", BackupReason.Manual, Ct);

        Assert.Equal(["stop orch-prod-broker", "start orch-prod-broker"], calls);
        Assert.Equal(["broker", "db"], set.Members.OrderBy(m => m.Order).Select(m => m.StackName));
        Assert.All(set.Members, m => Assert.Equal(set.Id, _store.GetAsync(m.ProjectName, m.BackupId, Ct).Result!.SetId));
        Assert.Equal("prod.example", set.SharedVariables.Single(v => v.Name == "DOMAIN").Value);
        Assert.Null(set.SharedVariables.Single(v => v.Name == "DB_ROOT").Value);
    }

    [Fact]
    public async Task RestoreIntoANewEnvironment_CreatesItWithTheSetsVariables()
    {
        var set = await _sut.CaptureAsync("prod", BackupReason.Manual, Ct);

        await _sut.RestoreAsync(set, Request("staging", ("DB_ROOT", "staging-root")), Ct);

        var staging = _networks.Items.Single(n => n.Name == "staging");
        Assert.Equal("prod.example", staging.EnvironmentVariables.Single(v => v.Name == "DOMAIN").Value);
        Assert.Equal("staging-root", _protector.Unprotect(staging.EnvironmentVariables.Single(v => v.Name == "DB_ROOT").Value));
        Assert.NotNull(await _stacks.GetAsync("orch-staging-broker", Ct));
        Assert.Equal("rows v1", ReadData("orch-staging-db"));
        await _dockerNetworks.Received(1).CreateNetworkAsync("staging", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RestoreIntoANewEnvironment_WithoutTheSecretVariable_IsRefused()
    {
        var set = await _sut.CaptureAsync("prod", BackupReason.Manual, Ct);

        var refused = await Assert.ThrowsAsync<RestoreRefusedException>(() => _sut.CheckRestoreAsync(set, Request("staging"), Ct));

        Assert.Contains("DB_ROOT", refused.Message);
    }

    [Fact]
    public async Task WhenOneStackFails_ANewEnvironment_IsRemovedAgain()
    {
        var set = await _sut.CaptureAsync("prod", BackupReason.Manual, Ct);
        _compose.ExecuteUpAsync(Arg.Any<string>(), "orch-staging-db", Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DockerOperationException("orch-staging-db", "up", "boom"));

        await Assert.ThrowsAsync<DockerOperationException>(() =>
            _sut.RestoreAsync(set, Request("staging", ("DB_ROOT", "x")), Ct));

        Assert.Null(await _stacks.GetAsync("orch-staging-broker", Ct));
        Assert.Null(await _stacks.GetAsync("orch-staging-db", Ct));
        Assert.DoesNotContain(_networks.Items, n => n.Name == "staging");
        await _dockerNetworks.Received(1).DeleteNetworkAsync("staging", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenOneStackFails_InPlace_EveryStackGetsItsDataBack_AndTheVariablesToo()
    {
        var set = await _sut.CaptureAsync("prod", BackupReason.Manual, Ct);

        // After the backup: newer data and a changed variable.
        WriteData("orch-prod-broker", "messages v2");
        WriteData("orch-prod-db", "rows v2");
        _networks.Items.Single(n => n.Name == "prod").EnvironmentVariables.Single(v => v.Name == "DOMAIN").Value = "changed.example";

        _compose.ExecuteUpAsync(Arg.Any<string>(), "orch-prod-db", Arg.Any<string>(), "up -d (environment restore)",
                Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DockerOperationException("orch-prod-db", "up", "boom"));

        await Assert.ThrowsAsync<DockerOperationException>(() => _sut.RestoreAsync(set, Request("prod"), Ct));

        // Back to the state just before the restore, not to the backup.
        Assert.Equal("messages v2", ReadData("orch-prod-broker"));
        Assert.Equal("rows v2", ReadData("orch-prod-db"));
        Assert.Equal("changed.example",
            _networks.Items.Single(n => n.Name == "prod").EnvironmentVariables.Single(v => v.Name == "DOMAIN").Value);
    }

    [Fact]
    public async Task RestoreInPlace_PutsTheDataOfTheMomentBack()
    {
        var set = await _sut.CaptureAsync("prod", BackupReason.Manual, Ct);
        WriteData("orch-prod-db", "rows v2");

        await _sut.RestoreAsync(set, Request("prod"), Ct);

        Assert.Equal("rows v1", ReadData("orch-prod-db"));
    }

    [Theory]
    [InlineData(BackupInterval.None, null, "2026-11-12T03:00:00Z", false)]
    [InlineData(BackupInterval.Daily, null, "2026-11-12T03:00:00Z", true)]
    [InlineData(BackupInterval.Daily, "2026-11-12T02:00:30Z", "2026-11-12T23:00:00Z", false)]
    [InlineData(BackupInterval.Daily, "2026-11-11T02:00:30Z", "2026-11-12T01:59:00Z", false)]
    [InlineData(BackupInterval.Daily, "2026-11-11T02:00:30Z", "2026-11-12T02:00:00Z", true)]
    [InlineData(BackupInterval.Weekly, "2026-11-10T02:00:30Z", "2026-11-12T02:00:00Z", false)]
    [InlineData(BackupInterval.Weekly, "2026-11-05T02:00:30Z", "2026-11-12T02:01:00Z", true)]
    public void Schedule_IsDue_OncePerSlot(BackupInterval interval, string? last, string now, bool due)
        => Assert.Equal(due, BackupScheduler.IsDue(interval, new TimeOnly(2, 0),
            last is null ? null : DateTime.Parse(last).ToUniversalTime(), DateTime.Parse(now).ToUniversalTime()));

    private void AddStack(string name, string network, string data, DateTime createdAt)
    {
        var project = $"orch-{network}-{name}";
        _stacks.Items.Add(new CustomStack
        {
            StackName = name, DockerProjectName = project, NetworkName = network, CreatedAt = createdAt,
            Network = _networks.Items.Single(n => n.Name == network)
        });

        var workspace = _files.GetInternalWorkspacePath(project);
        Directory.CreateDirectory(Path.Combine(workspace, "volumes", "data"));
        File.WriteAllText(Path.Combine(workspace, "docker-compose.yml"), "services: {app: {image: busybox}}");
        WriteData(project, data);
    }

    private void WriteData(string project, string data)
        => File.WriteAllText(Path.Combine(_files.GetInternalWorkspacePath(project), "volumes", "data", "content.txt"), data);

    private string ReadData(string project)
        => File.ReadAllText(Path.Combine(_files.GetInternalWorkspacePath(project), "volumes", "data", "content.txt"));

    private static EnvironmentRestoreRequest Request(string target, params (string Name, string Value)[] sharedSecrets)
        => new(target, new Dictionary<string, Dictionary<string, string>>(),
            sharedSecrets.ToDictionary(s => s.Name, s => s.Value));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private sealed class InMemoryStacks : IStackRepository
    {
        public readonly List<Stack> Items = [];
        public Task<Stack?> GetAsync(string dockerProjectName, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(s => s.DockerProjectName == dockerProjectName));
        public Task<List<Stack>> ListAsync(CancellationToken ct) => Task.FromResult(Items.ToList());
        public Task AddAsync(Stack stack, CancellationToken ct) { Items.Add(stack); return Task.CompletedTask; }
        public Task UpdateAsync(Stack stack, CancellationToken ct) => Task.CompletedTask;
        public Task DeleteAsync(string dockerProjectName, CancellationToken ct) { Items.RemoveAll(s => s.DockerProjectName == dockerProjectName); return Task.CompletedTask; }
    }

    private sealed class InMemoryNetworks : INetworkRepository
    {
        public readonly List<Network> Items = [];
        public Task<Network?> GetByNameAsync(string name, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(n => n.Name == name));
        public Task<List<Network>> ListAsync(CancellationToken ct) => Task.FromResult(Items.ToList());
        public Task AddAsync(Network network, CancellationToken ct) { Items.Add(network); return Task.CompletedTask; }
        public Task UpdateAsync(Network network, CancellationToken ct) => Task.CompletedTask;
        public Task DeleteAsync(string name, CancellationToken ct) { Items.RemoveAll(n => n.Name == name); return Task.CompletedTask; }
    }
}
