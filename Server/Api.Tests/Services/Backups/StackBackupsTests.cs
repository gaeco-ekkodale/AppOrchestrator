// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Formats.Tar;
using System.Text.Json;
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Storage;
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Backups;

/// <summary>Backup and restore against a real file system and the system tar.</summary>
public sealed class StackBackupsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "orch-backups", Guid.NewGuid().ToString("N"));
    private readonly string _workspace;
    private readonly IStackValuesService _values = Substitute.For<IStackValuesService>();
    private readonly IDockerProjectService _docker = Substitute.For<IDockerProjectService>();
    private readonly IStackRepository _stacks = Substitute.For<IStackRepository>();
    private readonly BackupStore _store;
    private readonly StackBackups _sut;

    private readonly RegistryStack _stack = new()
    {
        Id = Guid.NewGuid(),
        StackName = "demo",
        DockerProjectName = "orch-prod-demo",
        NetworkName = "prod",
        PackageId = "demo",
        PackageVersion = "1.0.0",
        Network = new Network
        {
            Name = "prod",
            EnvironmentVariables =
            [
                new EnvironmentVariable { Name = "KAFKA_ADDRESS", Value = "kafka:9092" },
                new EnvironmentVariable { Name = "UNUSED", Value = "x" }
            ]
        }
    };

    public StackBackupsTests()
    {
        var options = Options.Create(new OrchestratorOptions
        {
            RootPath = Path.Combine(_root, "orchestrator"),
            BackupRoot = Path.Combine(_root, "backups"),
            BackupRetentionManual = 2
        });

        _workspace = Path.Combine(_root, "orchestrator", "stacks", "orch-prod-demo");
        Directory.CreateDirectory(Path.Combine(_workspace, "package_files"));
        Directory.CreateDirectory(Path.Combine(_workspace, "volumes", "postgres"));
        File.WriteAllText(Path.Combine(_workspace, "docker-compose.yml"), """
            services:
              db:
                image: postgres:18
                environment:
                  KAFKA: ${KAFKA_ADDRESS}
                volumes:
                  - ${VOLUME_BASE_PATH}/postgres:/var/lib/postgresql/data
                  - /var/run/docker.sock:/var/run/docker.sock
            """);
        File.WriteAllText(Path.Combine(_workspace, ".env.schema.yaml"), "envSchema:\n  - name: DB_PASSWORD\n    type: password\n");
        File.WriteAllText(Path.Combine(_workspace, "icon.png"), "png");
        File.WriteAllText(Path.Combine(_workspace, ".env"), "LEGACY=1");
        File.WriteAllText(Path.Combine(_workspace, "package_files", "realm.json"), "{}");
        File.WriteAllText(Path.Combine(_workspace, "volumes", "postgres", "data.txt"), "rows v1");
        File.WriteAllText(Path.Combine(_workspace, "volumes", "top.txt"), "top v1");

        _values.GetViewAsync(_stack, Arg.Any<CancellationToken>())
            .Returns(new StackValuesView(new Dictionary<string, string> { ["HOST"] = "db" }, ["DB_PASSWORD"]));
        _values.ListAsync(_stack, Arg.Any<CancellationToken>()).Returns([new StackRevision { Number = 4 }]);
        _docker.GetAllProjectStatesAsync(Arg.Any<CancellationToken>())
            .Returns(StackTestData.Snapshot(("orch-prod-demo", StackTestData.AllRunning(1))));

        _store = new BackupStore(options, Substitute.For<ILogger<BackupStore>>());
        _sut = new StackBackups(
            _store,
            new TarArchiver(Substitute.For<ILogger<TarArchiver>>()),
            new FileService(null!, Substitute.For<ILogger<FileService>>(), options),
            _values,
            _stacks,
            _docker,
            Substitute.For<ICurrentActor>(),
            Substitute.For<ILogger<StackBackups>>());
    }

    [Fact]
    public async Task Capture_TakesTheWorkspaceAndData_ButNoSecretsAndNoEnvFile()
    {
        var manifest = await _sut.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);

        var directory = _store.BackupDirectory("orch-prod-demo", manifest.Id);
        Assert.Equal(["postgres", StackBackups.TopLevelFiles], manifest.Data.Select(d => d.Name));
        Assert.True(File.Exists(Path.Combine(directory, "workspace", "icon.png")));
        Assert.True(File.Exists(Path.Combine(directory, "workspace", "package_files", "realm.json")));
        Assert.False(File.Exists(Path.Combine(directory, "workspace", ".env")));
        Assert.False(Directory.Exists(Path.Combine(directory, "workspace", "volumes", "postgres")));

        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(directory, "values.json")));
        Assert.Equal(new Dictionary<string, string> { ["HOST"] = "db" }, values);
        Assert.Equal(["DB_PASSWORD"], manifest.SecretNames);
        Assert.Equal(["KAFKA_ADDRESS"], manifest.SharedVariableNames);
        Assert.Equal(["db: /var/run/docker.sock"], manifest.NotBackedUp);
        Assert.Equal(4, manifest.RevisionNumber);
        Assert.Equal("1.0.0", manifest.PackageVersion);

        Received.InOrder(() =>
        {
            _docker.StopProjectAsync("orch-prod-demo", Arg.Any<CancellationToken>());
            _docker.StartProjectAsync("orch-prod-demo", Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Capture_BeforeAnUpdate_LeavesTheStackStopped()
    {
        await _sut.CaptureAsync(_stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, ct: Ct);

        await _docker.Received(1).StopProjectAsync("orch-prod-demo", Arg.Any<CancellationToken>());
        await _docker.DidNotReceiveWithAnyArgs().StartProjectAsync(default!, default);
    }

    [Fact]
    public async Task RestoreFull_PutsWorkspaceDataAndValuesBack_AndDropsWhatCameLater()
    {
        var manifest = await _sut.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);

        File.WriteAllText(Path.Combine(_workspace, "docker-compose.yml"), "services: {changed: {}}");
        File.WriteAllText(Path.Combine(_workspace, "volumes", "postgres", "data.txt"), "rows v2");
        Directory.CreateDirectory(Path.Combine(_workspace, "volumes", "later"));
        _stack.PackageVersion = "2.0.0";

        await _sut.RestoreInPlaceAsync(_stack, manifest, RestoreMode.Full, ct: Ct);

        Assert.Contains("postgres:18", File.ReadAllText(Path.Combine(_workspace, "docker-compose.yml")));
        Assert.Equal("rows v1", File.ReadAllText(Path.Combine(_workspace, "volumes", "postgres", "data.txt")));
        Assert.Equal("top v1", File.ReadAllText(Path.Combine(_workspace, "volumes", "top.txt")));
        Assert.False(Directory.Exists(Path.Combine(_workspace, "volumes", "later")));
        Assert.Equal("1.0.0", _stack.PackageVersion);
        await _values.Received(1).RecordAsync(_stack, StackRevisionReason.Restored,
            Arg.Is<IReadOnlyDictionary<string, string>>(v => v["HOST"] == "db"), "1.0.0", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RestoreDataOnly_LeavesComposeAndValuesAlone()
    {
        var manifest = await _sut.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);

        File.WriteAllText(Path.Combine(_workspace, "docker-compose.yml"), "services: {changed: {}}");
        File.WriteAllText(Path.Combine(_workspace, "volumes", "postgres", "data.txt"), "rows v2");

        await _sut.RestoreInPlaceAsync(_stack, manifest, RestoreMode.DataOnly, ct: Ct);

        Assert.Contains("changed", File.ReadAllText(Path.Combine(_workspace, "docker-compose.yml")));
        Assert.Equal("rows v1", File.ReadAllText(Path.Combine(_workspace, "volumes", "postgres", "data.txt")));
        await _values.DidNotReceiveWithAnyArgs().RecordAsync(default!, default, default!, default, default);
    }

    [Fact]
    public async Task Verify_RefusesADamagedBackup()
    {
        var manifest = await _sut.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);
        var tarPath = Path.Combine(_store.BackupDirectory("orch-prod-demo", manifest.Id), "workspace", "volumes", "postgres.tar");
        await File.AppendAllTextAsync(tarPath, "garbage", Ct);

        await Assert.ThrowsAsync<InvalidDataException>(() => _sut.VerifyAsync(manifest, Ct));
    }

    [Fact]
    public async Task Retention_KeepsTheNewestPerReason()
    {
        for (var i = 0; i < 3; i++)
            await _sut.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);
        await _sut.CaptureAsync(_stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, ct: Ct);

        await _store.ApplyRetentionAsync("orch-prod-demo", new HashSet<string>(), Ct);

        var left = await _store.ListAsync("orch-prod-demo", Ct);
        Assert.Equal(2, left.Count(m => m.Reason == BackupReason.Manual));
        Assert.Single(left, m => m.Reason == BackupReason.BeforeUpdate);
    }

    [Fact]
    public async Task AnArchiveEscapingItsFolder_IsRefused()
    {
        var tarPath = Path.Combine(_root, "evil.tar");
        await using (var stream = File.Create(tarPath))
        await using (var writer = new TarWriter(stream))
        {
            var entry = new PaxTarEntry(TarEntryType.RegularFile, "../evil.txt") { DataStream = new MemoryStream("x"u8.ToArray()) };
            await writer.WriteEntryAsync(entry, Ct);
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => TarArchiver.EnsureContainedAsync(tarPath, Ct));
    }

    [Fact]
    public void DataOnly_FromAnotherVersion_NeedsConfirmation()
    {
        var older = BackupTestData.Manifest("orch-prod-demo", BackupReason.Manual, version: "0.9.0");

        Assert.Throws<InvalidOperationException>(() =>
            StackBackupWorkflow.EnsureVersionAccepted(_stack, older, RestoreMode.DataOnly, accepted: false));
        StackBackupWorkflow.EnsureVersionAccepted(_stack, older, RestoreMode.DataOnly, accepted: true);
        StackBackupWorkflow.EnsureVersionAccepted(_stack, older, RestoreMode.Full, accepted: false);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
