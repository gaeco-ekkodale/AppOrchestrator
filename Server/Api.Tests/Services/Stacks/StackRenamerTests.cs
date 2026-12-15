// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json;
using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Storage;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

/// <summary>A new id takes the workspace, the backups and the history along.</summary>
public sealed class StackRenamerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "orch-rename", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Rename_MovesWorkspaceBackupsAndHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = Options.Create(new OrchestratorOptions
        {
            RootPath = Path.Combine(_root, "orchestrator"),
            BackupRoot = Path.Combine(_root, "backups")
        });
        var files = new FileService(null!, Substitute.For<ILogger<FileService>>(), options);
        var store = new BackupStore(options, Substitute.For<ILogger<BackupStore>>());
        var stacks = Substitute.For<IStackRepository>();
        var records = Substitute.For<IOperationRecordRepository>();
        var docker = Substitute.For<IDockerProjectService>();
        docker.GetProjectStatusAsync("orch-prod-old", Arg.Any<CancellationToken>()).Returns(StackStatus.Running);

        var workspace = files.GetInternalWorkspacePath("orch-prod-old");
        Directory.CreateDirectory(Path.Combine(workspace, "volumes", "db"));
        File.WriteAllText(Path.Combine(workspace, "volumes", "db", "rows"), "data");

        var backup = BackupTestData.Manifest("orch-prod-old", BackupReason.Manual, setId: "20261112T000000Z-aaaaaa");
        var partial = store.BeginWrite("orch-prod-old", backup.Id);
        await store.CommitAsync(partial, backup, ct);
        await store.CommitSetAsync(new BackupSetManifest
        {
            Id = "20261112T000000Z-aaaaaa", CreatedAt = DateTime.UtcNow, Reason = BackupReason.Manual, NetworkName = "prod",
            SharedVariables = [], AllowedVersionSuffixes = [],
            Members = [new BackupSetMember("orch-prod-old", "old", backup.Id, 0)]
        }, ct);

        var stack = new CustomStack { StackName = "old", DockerProjectName = "orch-prod-old", NetworkName = "prod" };
        await new StackRenamer(stacks, records, docker, files, store, Substitute.For<ILogger<StackRenamer>>())
            .RenameAsync(stack, "orch-prod-new", ct);

        Assert.Equal("orch-prod-new", stack.DockerProjectName);
        Assert.Equal("data", File.ReadAllText(Path.Combine(files.GetInternalWorkspacePath("orch-prod-new"), "volumes", "db", "rows")));
        Assert.False(Directory.Exists(workspace));
        Assert.Equal("orch-prod-new", Assert.Single(await store.ListAsync("orch-prod-new", ct)).ProjectName);
        Assert.Equal("orch-prod-new", (await store.GetSetAsync("prod", "20261112T000000Z-aaaaaa", ct))!.Members.Single().ProjectName);
        await docker.Received(1).RemoveProjectAsync("orch-prod-old", Arg.Any<CancellationToken>());
        await records.Received(1).RenameProjectAsync("orch-prod-old", "orch-prod-new", Arg.Any<CancellationToken>());
        await stacks.Received(1).UpdateAsync(stack, Arg.Any<CancellationToken>());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
