// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Infrastructure.Repositories;
using Shouldly;

namespace Gaeco.AppOrchestrator.Infrastructure.Tests.Repositories;

public class OpenDeploymentRepositoryTests
{
    [Fact]
    public async Task UpsertAsync_ReplacesTheEntryOfTheSameDeploymentAndProject()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new OpenDeploymentRepository(db);
        var ct = TestContext.Current.CancellationToken;
        var deploymentId = Guid.NewGuid();

        await sut.UpsertAsync(Entry(deploymentId, "orch-a", hooks: null), ct);
        await sut.UpsertAsync(Entry(deploymentId, "orch-a", hooks: "platform-registration"), ct);
        await sut.UpsertAsync(Entry(deploymentId, "orch-b", hooks: ""), ct);

        var open = await sut.ListByDeploymentAsync(deploymentId, ct);
        open.Select(d => d.ProjectName).ShouldBe(["orch-a", "orch-b"], ignoreOrder: true);
        open.Single(d => d.ProjectName == "orch-a").Hooks.ShouldBe("platform-registration");
    }

    [Fact]
    public async Task ListByOperationAsync_FindsWhatTheOperationLastWorkedOn()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new OpenDeploymentRepository(db);
        var ct = TestContext.Current.CancellationToken;
        var interrupted = Entry(Guid.NewGuid(), "orch-a", hooks: null);
        await sut.UpsertAsync(interrupted, ct);
        await sut.UpsertAsync(Entry(Guid.NewGuid(), "orch-b", hooks: null), ct);

        (await sut.ListByOperationAsync(interrupted.OperationId, ct)).Single().ProjectName.ShouldBe("orch-a");
    }

    [Fact]
    public async Task DeleteAsync_RemovesOnlyThatEntry_AndToleratesAMissingOne()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new OpenDeploymentRepository(db);
        var ct = TestContext.Current.CancellationToken;
        var deploymentId = Guid.NewGuid();
        await sut.UpsertAsync(Entry(deploymentId, "orch-a", hooks: null), ct);
        await sut.UpsertAsync(Entry(deploymentId, "orch-b", hooks: null), ct);

        await sut.DeleteAsync(deploymentId, "orch-a", ct);
        await sut.DeleteAsync(deploymentId, "orch-a", ct);

        (await sut.ListByDeploymentAsync(deploymentId, ct)).Single().ProjectName.ShouldBe("orch-b");
    }

    private static OpenDeployment Entry(Guid deploymentId, string project, string? hooks) => new()
    {
        DeploymentId = deploymentId,
        ProjectName = project,
        OperationId = deploymentId,
        StackName = project,
        NetworkName = "prod",
        PackageId = "usecase",
        Hooks = hooks,
        PreparedAt = DateTime.UtcNow
    };
}
