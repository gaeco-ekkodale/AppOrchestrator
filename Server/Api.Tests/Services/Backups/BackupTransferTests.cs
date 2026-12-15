// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.IO.Compression;
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Storage;
using Gaeco.AppOrchestrator.Api.Tests.Endpoints.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Backups;

/// <summary>Moving a backup to another instance, and restoring it there as a new stack.</summary>
public sealed class BackupTransferTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "orch-transfer", Guid.NewGuid().ToString("N"));
    private readonly Instance _source;
    private readonly Instance _target;

    private readonly RegistryStack _stack = new()
    {
        Id = Guid.NewGuid(),
        StackName = "demo",
        DockerProjectName = "orch-prod-demo",
        NetworkName = "prod",
        PackageId = "demo",
        PackageVersion = "1.0.0",
        AppRegistry = new AppRegistry { Name = "main", BaseUrl = "https://registry.example/" }
    };

    public BackupTransferTests()
    {
        _source = new Instance(Path.Combine(_root, "source"));
        _target = new Instance(Path.Combine(_root, "target"));

        var workspace = _source.Files.GetInternalWorkspacePath("orch-prod-demo");
        Directory.CreateDirectory(Path.Combine(workspace, "volumes", "postgres"));
        File.WriteAllText(Path.Combine(workspace, "docker-compose.yml"), "services: {db: {image: postgres:18}}");
        File.WriteAllText(Path.Combine(workspace, ".env.schema.yaml"),
            "envSchema:\n  - name: DB_PASSWORD\n    type: password\n    required: true\n  - name: HOST\n    required: true\n");
        File.WriteAllText(Path.Combine(workspace, "volumes", "postgres", "data.txt"), "rows");

        _source.Values.GetViewAsync(_stack, Arg.Any<CancellationToken>())
            .Returns(new StackValuesView(new Dictionary<string, string> { ["HOST"] = "db" }, ["DB_PASSWORD"]));
        _source.Values.ListAsync(_stack, Arg.Any<CancellationToken>()).Returns([]);
        _source.Docker.GetAllProjectStatesAsync(Arg.Any<CancellationToken>()).Returns(StackTestData.Snapshot());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("correct horse battery")]
    public async Task AnExport_ImportsOnAnotherInstance_AsTheSameBackup(string? password)
    {
        var manifest = await _source.Backups.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);
        var file = await Export(manifest, password);

        await using var upload = File.OpenRead(file);
        var imported = await _target.Transfer.ImportAsync(upload, password, Ct);

        var backup = Assert.Single(imported.Backups);
        Assert.Equal(manifest.Id, backup.Id);
        Assert.Equal(BackupReason.Imported, backup.Reason);
        await _target.Backups.VerifyAsync(backup, Ct);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_target.Store.Root, "_staging")));
    }

    [Fact]
    public async Task AnEncryptedExport_WithTheWrongPassword_IsRefused()
    {
        var manifest = await _source.Backups.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);
        var file = await Export(manifest, "right password");

        await using var upload = File.OpenRead(file);
        await Assert.ThrowsAsync<InvalidDataException>(() => _target.Transfer.ImportAsync(upload, "wrong password", Ct));
        Assert.Empty(await _target.Store.ListAsync("orch-prod-demo", Ct));
    }

    [Fact]
    public async Task ImportingTheSameBackupTwice_IsRefused()
    {
        var manifest = await _source.Backups.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);
        var file = await Export(manifest, null);

        await using (var first = File.OpenRead(file))
            await _target.Transfer.ImportAsync(first, null, Ct);

        await using var second = File.OpenRead(file);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _target.Transfer.ImportAsync(second, null, Ct));
    }

    [Fact]
    public async Task AnExportWithAPathOutsideItself_IsRefused()
    {
        var zipPath = Path.Combine(_root, "evil.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("export.json").Open()))
                writer.Write("""{"type":"Stack","id":"x","exportedAt":"2026-11-12T00:00:00Z"}""");
            using (var writer = new StreamWriter(zip.CreateEntry("../../escaped.txt").Open()))
                writer.Write("nope");
        }

        await using var upload = File.OpenRead(zipPath);
        await Assert.ThrowsAsync<InvalidDataException>(() => _target.Transfer.ImportAsync(upload, null, Ct));
    }

    [Fact]
    public async Task Encryption_DetectsACutOffFile()
    {
        var plain = new byte[3 * 1024 * 1024 + 17];
        Random.Shared.NextBytes(plain);

        using var encrypted = new MemoryStream();
        await BackupEncryption.EncryptAsync(new MemoryStream(plain), encrypted, "pw", Ct);

        using var decrypted = new MemoryStream();
        await BackupEncryption.DecryptAsync(new MemoryStream(encrypted.ToArray()), decrypted, "pw", Ct);
        Assert.Equal(plain, decrypted.ToArray());

        var cut = encrypted.ToArray()[..^40];
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            BackupEncryption.DecryptAsync(new MemoryStream(cut), new MemoryStream(), "pw", Ct));
    }

    [Fact]
    public async Task RestoringAsNew_IsRefused_WithoutTheRequiredSecret_OrAnUnknownRegistry()
    {
        var manifest = await _source.Backups.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);
        _source.Networks.GetByNameAsync("test", Arg.Any<CancellationToken>()).Returns(new Network { Name = "test" });
        var sut = _source.RestoreAsNew();

        _source.Registries.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
        var unknown = await Assert.ThrowsAsync<RestoreRefusedException>(() =>
            sut.CheckAsync(manifest, "copy", "test", new Dictionary<string, string> { ["DB_PASSWORD"] = "pw" }, Ct));
        Assert.Contains("not registered", unknown.Message);

        _source.Registries.ListAsync(Arg.Any<CancellationToken>())
            .Returns([new AppRegistry { Name = "main", BaseUrl = "https://REGISTRY.example" }]);
        var missing = await Assert.ThrowsAsync<RestoreRefusedException>(() =>
            sut.CheckAsync(manifest, "copy", "test", new Dictionary<string, string>(), Ct));
        Assert.Contains("DB_PASSWORD", missing.Message);

        await sut.CheckAsync(manifest, "copy", "test", new Dictionary<string, string> { ["DB_PASSWORD"] = "pw" }, Ct);
    }

    [Fact]
    public async Task RestoringAsNew_UnderATakenName_IsAConflict()
    {
        var manifest = await _source.Backups.CaptureAsync(_stack, BackupReason.Manual, StopMode.StopAndRestart, ct: Ct);
        _source.Networks.GetByNameAsync("prod", Arg.Any<CancellationToken>()).Returns(new Network { Name = "prod" });
        _source.Stacks.GetAsync("orch-prod-demo", Arg.Any<CancellationToken>()).Returns(_stack);

        var refused = await Assert.ThrowsAsync<RestoreRefusedException>(() =>
            _source.RestoreAsNew().CheckAsync(manifest, "demo", "prod", new Dictionary<string, string>(), Ct));

        Assert.Equal(409, refused.StatusCode);
    }

    private async Task<string> Export(BackupManifest manifest, string? password)
        => await _source.Transfer.ExportAsync(
            manifest.ProjectName,
            new BackupExportInfo { Type = "Stack", Id = manifest.Id, ExportedAt = DateTime.UtcNow },
            [manifest], new Dictionary<string, string>(), password, Ct);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>One orchestrator: its own root, store and backup services.</summary>
    private sealed class Instance
    {
        public readonly IStackValuesService Values = Substitute.For<IStackValuesService>();
        public readonly IDockerProjectService Docker = Substitute.For<IDockerProjectService>();
        public readonly IStackRepository Stacks = Substitute.For<IStackRepository>();
        public readonly INetworkRepository Networks = Substitute.For<INetworkRepository>();
        public readonly IAppRegistryRepository Registries = Substitute.For<IAppRegistryRepository>();
        public readonly IFileService Files;
        public readonly BackupStore Store;
        public readonly StackBackups Backups;
        public readonly BackupTransfer Transfer;

        public Instance(string root)
        {
            var options = Options.Create(new OrchestratorOptions
            {
                RootPath = Path.Combine(root, "orchestrator"),
                BackupRoot = Path.Combine(root, "backups")
            });

            Files = new FileService(null!, Substitute.For<ILogger<FileService>>(), options);
            Store = new BackupStore(options, Substitute.For<ILogger<BackupStore>>());
            Backups = new StackBackups(Store, new TarArchiver(Substitute.For<ILogger<TarArchiver>>()), Files, Values,
                Stacks, Docker, Substitute.For<ICurrentActor>(), Substitute.For<ILogger<StackBackups>>());
            Transfer = new BackupTransfer(Store, Backups, Substitute.For<ILogger<BackupTransfer>>());
        }

        public RestoreAsNew RestoreAsNew() => new(
            Store, Backups, Stacks, Networks, Registries, Files, Substitute.For<IComposeOperationExecutor>(), Docker,
            Substitute.For<ILogger<RestoreAsNew>>());
    }
}
