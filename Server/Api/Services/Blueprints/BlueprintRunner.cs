// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Blueprints;

/// <summary>What happened to one package in a run.</summary>
public sealed record BlueprintRunItem
{
    public required string StackName { get; init; }
    public required string ProjectName { get; init; }
    public required BlueprintAction Action { get; init; }
    public string? FromVersion { get; init; }
    public required string ToVersion { get; init; }

    /// <summary><c>Pending</c>, <c>Done</c>, <c>Failed</c>, <c>RolledBack</c>, <c>Removed</c> or <c>Skipped</c>.</summary>
    public string State { get; set; } = "Pending";

    public string? BackupId { get; set; }
    public string? Error { get; set; }
}

public interface IBlueprintRunner
{
    /// <summary>
    /// Applies a plan that has no problems. Steps run one after the other, packages in a step
    /// side by side. If one package fails, the run is undone: new stacks are removed, updated
    /// ones restored from the backup taken before the run.
    /// </summary>
    Task<BlueprintRun> RunAsync(BlueprintPlan plan, string blueprintYaml, bool prune, IOperationContext context, CancellationToken ct = default);
}

/// <inheritdoc cref="IBlueprintRunner"/>
public class BlueprintRunner(
    IServiceScopeFactory scopeFactory,
    IStackBackups stackBackups,
    IRestoreAsNew restoreAsNew,
    IStackRepository stackRepository,
    IProjectRepository projectRepository,
    IBlueprintRunRepository runRepository,
    IDockerProjectService docker,
    IComposeOperationExecutor composeExecutor,
    IFileService fileService,
    ICurrentActor actor,
    ICurrentOperation currentOperation,
    ILogger<BlueprintRunner> logger)
    : IBlueprintRunner
{
    private static readonly TimeSpan RollbackTimeout = TimeSpan.FromMinutes(30);
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public async Task<BlueprintRun> RunAsync(
        BlueprintPlan plan, string blueprintYaml, bool prune, IOperationContext context, CancellationToken ct = default)
    {
        if (!plan.CanRun)
            throw new InvalidOperationException("The blueprint has problems; plan it first.");

        var items = plan.Apps.ToDictionary(a => a.ProjectName, a => new BlueprintRunItem
        {
            StackName = a.StackName,
            ProjectName = a.ProjectName,
            Action = a.Action,
            FromVersion = a.FromVersion,
            ToVersion = a.ToVersion,
            State = a.Action == BlueprintAction.Unchanged ? "Skipped" : "Pending"
        });

        var run = new BlueprintRun
        {
            Id = Guid.NewGuid(),
            ProjectName = plan.ProjectName,
            OperationId = context.OperationId,
            Status = "Running",
            Blueprint = blueprintYaml,
            Items = JsonSerializer.Serialize(items.Values, Json),
            StartedBy = actor.Name
        };
        await runRepository.AddAsync(run, ct);

        var backups = new Dictionary<string, BackupManifest>();
        var attempted = new ConcurrentBag<PlannedApp>();

        try
        {
            // Every stack that changes is backed up before the first one changes: one point
            // to go back to for all of them.
            foreach (var app in plan.Apps.Where(a => a.Action == BlueprintAction.Update))
            {
                context.Report($"Backing up {app.StackName}");
                backups[app.ProjectName] = await stackBackups.CaptureAsync(
                    app.Existing!, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, ct: ct);
                items[app.ProjectName].BackupId = backups[app.ProjectName].Id;
            }

            foreach (var step in plan.Apps.Where(a => a.Action != BlueprintAction.Unchanged).GroupBy(a => a.Step).OrderBy(g => g.Key))
            {
                context.Report($"Step {step.Key + 1}");
                var results = await Task.WhenAll(step.Select(app => ApplyAsync(app, plan.NetworkName, backups, attempted, items, context, ct)));
                if (results.FirstOrDefault(r => r is not null) is { } failure)
                    throw failure;
            }

            await CommitAsync(plan, blueprintYaml, ct);

            if (prune)
                await PruneAsync(plan, context, ct);

            run.Status = "Succeeded";
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Blueprint run {Run} of {Project} failed - undoing it.", run.Id, plan.ProjectName);
            context.Log("stderr", $"Failed: {ex.Message} Undoing the run.");

            var clean = await RollBackAsync(plan, backups, attempted, items, context);
            run.Status = clean ? "RolledBack" : "RollbackFailed";
            run.Error = ex.Message;
            throw;
        }
        finally
        {
            run.Items = JsonSerializer.Serialize(items.Values, Json);
            run.FinishedAt = DateTime.UtcNow;
            await runRepository.UpdateAsync(run, CancellationToken.None);
        }

        return run;
    }

    /// <summary>One package, in a scope of its own so packages of a step can run side by side.</summary>
    private async Task<Exception?> ApplyAsync(
        PlannedApp app, string networkName, Dictionary<string, BackupManifest> backups, ConcurrentBag<PlannedApp> attempted,
        Dictionary<string, BlueprintRunItem> items, IOperationContext context, CancellationToken ct)
    {
        attempted.Add(app);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICurrentActor>().ActAs(actor.Name);
            scope.ServiceProvider.GetRequiredService<ICurrentOperation>().Enter(context, currentOperation.DeploymentId);
            var deployment = scope.ServiceProvider.GetRequiredService<IStackDeploymentService>();
            var lifecycle = scope.ServiceProvider.GetRequiredService<StackLifecycleDispatcher>();
            var progress = new OperationLogProgress(context);

            if (app.Action == BlueprintAction.Install)
            {
                var command = new CreateStackFromRegistryCommand(
                    app.StackName, app.Registry!.Id, app.PackageId, app.ToVersion,
                    new Dictionary<string, string>(app.Values ?? new Dictionary<string, string>()),
                    networkName);
                await deployment.ReserveFromRegistryAsync(command, ct);
                await deployment.ProvisionFromRegistryAsync(command, progress, ct);
                await lifecycle.AfterDeployAsync(command.NetworkName, app.ProjectName, app.StackName,
                    StackLifecycleTrigger.Created, context, ct, app.PackageId);
            }
            else
            {
                var stack = await deployment.UpdateAsync(new UpdateStackCommand(
                    app.ProjectName, null,
                    app.VersionChanges ? app.ToVersion : null,
                    app.Values is null ? null : new Dictionary<string, string>(app.Values),
                    null,
                    backups.GetValueOrDefault(app.ProjectName)), progress, ct);

                await lifecycle.AfterDeployAsync(stack.NetworkName, app.ProjectName, app.StackName,
                    StackLifecycleTrigger.Updated, context, ct, app.PackageId);
            }

            items[app.ProjectName].State = "Done";
            return null;
        }
        catch (Exception ex)
        {
            items[app.ProjectName].State = "Failed";
            items[app.ProjectName].Error = ex.Message;
            return ex;
        }
    }

    /// <summary>After success: the project remembers its blueprint and owns its stacks.</summary>
    private async Task CommitAsync(BlueprintPlan plan, string blueprintYaml, CancellationToken ct)
    {
        var project = await projectRepository.GetAsync(plan.ProjectName, ct)
            ?? new Project { Name = plan.ProjectName, NetworkName = plan.NetworkName, CreatedAt = DateTime.UtcNow };
        project.Blueprint = blueprintYaml;
        project.UpdatedAt = DateTime.UtcNow;
        await projectRepository.SaveAsync(project, ct);

        foreach (var app in plan.Apps)
        {
            var stack = await stackRepository.GetAsync(app.ProjectName, ct);
            if (stack is null) continue;

            stack.BlueprintProject = plan.ProjectName;
            stack.IsProtected = app.Protected;
            await stackRepository.UpdateAsync(stack, ct);
        }
    }

    /// <summary>
    /// Removes stacks the blueprint no longer lists, after a backup. Runs after the commit: a
    /// stack that cannot be removed is reported, the run itself stands.
    /// </summary>
    private async Task PruneAsync(BlueprintPlan plan, IOperationContext context, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICurrentOperation>().Enter(context, currentOperation.DeploymentId);
        var deployment = scope.ServiceProvider.GetRequiredService<IStackDeploymentService>();
        var lifecycle = scope.ServiceProvider.GetRequiredService<StackLifecycleDispatcher>();

        foreach (var projectName in plan.NotInBlueprint)
        {
            try
            {
                var stack = await stackRepository.GetAsync(projectName, ct);
                if (stack is null) continue;
                if (stack.IsProtected)
                {
                    context.Log("stderr", $"Not removed, protected: {projectName}");
                    continue;
                }

                var backup = await stackBackups.CaptureAsync(stack, BackupReason.BeforeUpdate, StopMode.StopAndLeaveStopped, ct: ct);
                await deployment.DeleteAsync(projectName, ct);
                await lifecycle.AfterDeleteAsync(
                    stack.NetworkName, projectName, stack.StackName, context, ct, StackPackage.PackageIdOf(stack));
                context.Log("stdout", $"Removed {projectName}; backup {backup.Id} kept.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not remove {Project} that the blueprint no longer lists.", projectName);
                context.Log("stderr", $"Could not remove {projectName}: {ex.Message}");
            }
        }
    }

    /// <returns>Whether every step of the rollback succeeded.</returns>
    private async Task<bool> RollBackAsync(
        BlueprintPlan plan, Dictionary<string, BackupManifest> backups, ConcurrentBag<PlannedApp> attempted,
        Dictionary<string, BlueprintRunItem> items, IOperationContext context)
    {
        using var cts = new CancellationTokenSource(RollbackTimeout);
        var ct = cts.Token;
        var clean = true;
        var touched = attempted.Select(a => a.ProjectName).ToHashSet(StringComparer.Ordinal);

        foreach (var app in plan.Apps.Where(a => a.Action != BlueprintAction.Unchanged).OrderByDescending(a => a.Step))
        {
            try
            {
                if (app.Action == BlueprintAction.Install)
                {
                    if (!touched.Contains(app.ProjectName)) continue;
                    await restoreAsNew.RemoveAsync(app.ProjectName);
                    items[app.ProjectName].State = "Removed";
                }
                else if (backups.TryGetValue(app.ProjectName, out var backup))
                {
                    var stack = await stackRepository.GetAsync(app.ProjectName, ct)
                        ?? throw new InvalidOperationException($"Stack '{app.ProjectName}' disappeared.");

                    // Not touched yet: only stopped by the backup, so it just starts again.
                    if (touched.Contains(app.ProjectName))
                    {
                        await docker.StopProjectAsync(app.ProjectName, ct);
                        await stackBackups.RestoreInPlaceAsync(stack, backup, RestoreMode.Full, ct: ct);
                    }

                    await composeExecutor.ExecuteUpAsync(
                        fileService.GetInternalWorkspacePath(app.ProjectName), app.ProjectName, stack.NetworkName ?? "",
                        "up -d (undo blueprint)", ct: ct);
                    items[app.ProjectName].State = "RolledBack";
                }
            }
            catch (Exception ex)
            {
                clean = false;
                logger.LogError(ex, "Could not undo {Project}.", app.ProjectName);
                context.Log("stderr", $"Could not undo {app.ProjectName}: {ex.Message}");
            }
        }

        return clean;
    }
}
