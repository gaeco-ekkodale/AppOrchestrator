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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

/// <summary>An update is preceded by a full backup, and undone from it when it fails.</summary>
public class StackBackupServiceTests
{
    private const string Workspace = "C:\\tmp\\orch-demo";

    private readonly IFileService _fileService = Substitute.For<IFileService>();
    private readonly IComposeOperationExecutor _composeExecutor = Substitute.For<IComposeOperationExecutor>();
    private readonly IStackValuesService _stackValues = Substitute.For<IStackValuesService>();
    private readonly IStackBackups _backups = Substitute.For<IStackBackups>();
    private readonly IDockerProjectService _docker = Substitute.For<IDockerProjectService>();
    private readonly StackRevision _recorded = new() { Id = 42, Number = 3 };
    private readonly BackupManifest _beforeUpdate = BackupTestData.Manifest("orch-demo", BackupReason.BeforeUpdate);

    private readonly CustomStack _stack = new() { StackName = "demo", DockerProjectName = "orch-demo" };

    public StackBackupServiceTests()
    {
        _fileService.GetInternalWorkspacePath("orch-demo").Returns(Workspace);
        _stackValues
            .RecordAsync(Arg.Any<Stack>(), Arg.Any<StackRevisionReason>(),
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_recorded);
        _backups.CaptureAsync(_stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, null, Arg.Any<CancellationToken>())
            .Returns(_beforeUpdate);
    }

    [Fact]
    public async Task BacksUpFirst_ThenRecordsTheValues_ThenRunsCompose()
    {
        var values = new Dictionary<string, string> { ["A"] = "B" };

        await CreateSut().ApplyWithBackupAsync(
            _stack, Compose(), values, StackRevisionReason.Updated, "1.0.1", "shared-net",
            packageZip: null, progress: null, ct: TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _backups.CaptureAsync(_stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, null, Arg.Any<CancellationToken>());
            _fileService.WriteComposeFileAsync(Workspace, Arg.Any<Stream>(), Arg.Any<CancellationToken>());
            _stackValues.RecordAsync(_stack, StackRevisionReason.Updated, values, "1.0.1", Arg.Any<CancellationToken>());
            _composeExecutor.ExecuteUpAsync(
                Workspace, "orch-demo", "shared-net", Arg.Any<string>(),
                Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>());
        });
        await _backups.DidNotReceiveWithAnyArgs().RestoreInPlaceAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task WhenComposeFails_DiscardsTheValues_AndRestoresWorkspaceAndData()
    {
        _composeExecutor.ExecuteUpAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException(new DockerOperationException("orch-demo", "up -d (update)", "first update failed")),
                _ => Task.CompletedTask);

        await Assert.ThrowsAsync<DockerOperationException>(() =>
            CreateSut().ApplyWithBackupAsync(
                _stack, Compose(), new Dictionary<string, string> { ["A"] = "B" }, StackRevisionReason.Updated,
                "1.0.1", "shared-net", packageZip: null, progress: null, ct: TestContext.Current.CancellationToken));

        Received.InOrder(() =>
        {
            _stackValues.DiscardAsync(_recorded, Arg.Any<CancellationToken>());
            _docker.StopProjectAsync("orch-demo", Arg.Any<CancellationToken>());
            _backups.RestoreInPlaceAsync(_stack, _beforeUpdate, RestoreMode.Full, null, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task WhenTheBackupFails_NothingIsChanged()
    {
        _backups.CaptureAsync(_stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, null, Arg.Any<CancellationToken>())
            .Returns<BackupManifest>(_ => throw new IOException("disk full"));

        await Assert.ThrowsAsync<IOException>(() =>
            CreateSut().ApplyWithBackupAsync(
                _stack, Compose(), new Dictionary<string, string>(), StackRevisionReason.Updated,
                "1.0.1", "shared-net", packageZip: null, progress: null, ct: TestContext.Current.CancellationToken));

        await _fileService.DidNotReceiveWithAnyArgs().WriteComposeFileAsync(default!, default!, default);
        await _stackValues.DidNotReceiveWithAnyArgs().RecordAsync(default!, default, default!, default, default);
    }

    private StackBackupService CreateSut() => new(
        _fileService,
        _composeExecutor,
        _stackValues,
        _backups,
        _docker,
        new BackupStore(Options.Create(new OrchestratorOptions { BackupRoot = Path.Combine(Path.GetTempPath(), "orch-backup-tests", Guid.NewGuid().ToString("N")) }),
            Substitute.For<ILogger<BackupStore>>()),
        Substitute.For<ILogger<StackBackupService>>());

    private static MemoryStream Compose() => new(System.Text.Encoding.UTF8.GetBytes("services:{}"));
}
