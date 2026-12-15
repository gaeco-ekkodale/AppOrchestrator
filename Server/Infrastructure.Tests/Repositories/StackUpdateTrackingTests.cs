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

/// <summary>
/// An update loads the stack once and saves it at the end; in between the deployment
/// transaction stores its open entry and the compose executor records the deployment, all in
/// the same DbContext.
/// </summary>
public class StackUpdateTrackingTests
{
    [Fact]
    public async Task TwoUpdatesInARow_WithAnOpenDeploymentInBetween_SaveTheStack()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var ct = TestContext.Current.CancellationToken;
        var stacks = new StackRepository(db);
        var openDeployments = new OpenDeploymentRepository(db);

        var registry = new AppRegistry { Name = "Main", BaseUrl = "https://registry.local" };
        var network = new Network { Name = "prod" };
        db.AppRegistries.Add(registry);
        db.Networks.Add(network);
        await db.SaveChangesAsync(ct);
        await stacks.AddAsync(new RegistryStack
        {
            Id = Guid.NewGuid(),
            StackName = "esg",
            DockerProjectName = "orch-esg-prod",
            AppRegistryId = registry.Id,
            PackageId = "esg",
            PackageVersion = "1.0.0",
            NetworkName = network.Name,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        }, ct);

        foreach (var version in new[] { "1.0.1", "1.0.2" })
        {
            await SimulateUpdateAsync(stacks, openDeployments, "orch-esg-prod", version, ct);
            var stored = (RegistryStack)(await stacks.GetAsync("orch-esg-prod", ct))!;
            stored.PackageVersion.ShouldBe(version);
            stored.LastDeployedAt.ShouldNotBeNull();
        }
    }

    /// <summary>The order of database calls in <c>StackDeploymentService.UpdateAsync</c>.</summary>
    private static async Task SimulateUpdateAsync(
        StackRepository stacks, OpenDeploymentRepository openDeployments, string project, string version, CancellationToken ct)
    {
        // UpdateStackHandler reads the stack before, StackDeploymentService.UpdateAsync loads it.
        _ = await stacks.GetAsync(project, ct);
        var stack = (RegistryStack)(await stacks.GetAsync(project, ct))!;
        var deploymentId = Guid.NewGuid();

        // DeploymentTransaction.PrepareAsync: the executor loads the stack again, the entry is
        // stored before and after the hooks are asked.
        var forHooks = (await stacks.GetAsync(project, ct))!;
        var entry = new OpenDeployment
        {
            DeploymentId = deploymentId,
            ProjectName = forHooks.DockerProjectName,
            OperationId = deploymentId,
            StackName = forHooks.StackName,
            NetworkName = "prod",
            PackageId = "esg",
            Hooks = null,
            PreparedAt = DateTime.UtcNow
        };
        await openDeployments.UpsertAsync(entry, ct);
        entry.Hooks = "platform-registration";
        await openDeployments.UpsertAsync(entry, ct);

        // ComposeOperationExecutor.RecordDeploymentAsync after a successful compose up.
        var recorded = (await stacks.GetAsync(project, ct))!;
        recorded.LastDeployedAt = DateTime.UtcNow;
        await stacks.UpdateAsync(recorded, ct);

        stack.PackageVersion = version;
        stack.UpdatedAt = DateTime.UtcNow;
        await stacks.UpdateAsync(stack, ct);

        // The handler commits the transaction once the stack runs.
        await openDeployments.DeleteAsync(deploymentId, project, ct);
    }
}
