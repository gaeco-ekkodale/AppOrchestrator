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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

/// <summary>The open deployments table, in memory and shared like the database would be.</summary>
internal sealed class FakeOpenDeployments : IOpenDeploymentRepository
{
    private readonly object _gate = new();
    private readonly List<OpenDeployment> _rows = [];

    public IReadOnlyList<OpenDeployment> Rows
    {
        get { lock (_gate) return _rows.ToList(); }
    }

    public Task UpsertAsync(OpenDeployment deployment, CancellationToken ct)
    {
        lock (_gate)
        {
            _rows.RemoveAll(r => r.DeploymentId == deployment.DeploymentId && r.ProjectName == deployment.ProjectName);
            _rows.Add(Copy(deployment));
        }
        return Task.CompletedTask;
    }

    public Task<List<OpenDeployment>> ListByDeploymentAsync(Guid deploymentId, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(_rows.Where(r => r.DeploymentId == deploymentId).Select(Copy).ToList());
    }

    public Task<List<OpenDeployment>> ListByOperationAsync(Guid operationId, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(_rows.Where(r => r.OperationId == operationId).Select(Copy).ToList());
    }

    public Task DeleteAsync(Guid deploymentId, string projectName, CancellationToken ct)
    {
        lock (_gate) _rows.RemoveAll(r => r.DeploymentId == deploymentId && r.ProjectName == projectName);
        return Task.CompletedTask;
    }

    private static OpenDeployment Copy(OpenDeployment d) => new()
    {
        DeploymentId = d.DeploymentId,
        ProjectName = d.ProjectName,
        OperationId = d.OperationId,
        StackName = d.StackName,
        NetworkName = d.NetworkName,
        PackageId = d.PackageId,
        Hooks = d.Hooks,
        PreparedAt = d.PreparedAt
    };
}

/// <summary>A hook that writes down what it was told, in order.</summary>
internal sealed class RecordingHook(
    string name = "recorder",
    Func<StackDeployment, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?>? prepare = null)
    : IStackLifecycleHook
{
    private readonly object _gate = new();

    public string Name => name;

    public List<(string Phase, StackDeployment Deployment)> Calls { get; } = [];

    public IEnumerable<string> Phases
    {
        get { lock (_gate) return Calls.Select(c => c.Phase).ToList(); }
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?> OnBeforeDeployAsync(
        StackDeployment deployment, CancellationToken ct)
    {
        Record("prepare", deployment);
        return Task.FromResult(prepare is null
            ? new Dictionary<string, IReadOnlyDictionary<string, string>>()
            : prepare(deployment));
    }

    public Task OnDeploySucceededAsync(StackDeployment deployment, CancellationToken ct)
    {
        Record("commit", deployment);
        return Task.CompletedTask;
    }

    public Task OnDeployFailedAsync(StackDeployment deployment, CancellationToken ct)
    {
        Record("abort", deployment);
        return Task.CompletedTask;
    }

    public Task OnAfterDeployAsync(StackLifecycleContext context, CancellationToken ct) => Task.CompletedTask;

    private void Record(string phase, StackDeployment deployment)
    {
        lock (_gate) Calls.Add((phase, deployment));
    }
}

/// <summary>Writes the operation transcript into lists.</summary>
internal sealed class RecordingOperationContext(Guid? operationId = null) : IOperationContext
{
    public Guid OperationId { get; } = operationId ?? Guid.NewGuid();

    public List<string> Steps { get; } = [];

    public List<(string Stream, string Text)> Lines { get; } = [];

    public void Report(string step) => Steps.Add(step);

    public void Log(string stream, string text) => Lines.Add((stream, text));
}

internal static class Deployments
{
    /// <summary>A transaction as the worker sets it up for one operation.</summary>
    public static (DeploymentTransaction Transaction, ICurrentOperation Current) Transaction(
        FakeOpenDeployments openDeployments, IOperationContext context, params IStackLifecycleHook[] hooks)
    {
        var current = new CurrentOperation();
        current.Enter(context);
        var lifecycle = new StackLifecycleDispatcher(hooks, Substitute.For<ILogger<StackLifecycleDispatcher>>());
        return (new DeploymentTransaction(current, openDeployments, lifecycle), current);
    }

    public static RegistryStack Stack(string projectName = "orch-prod-usecase", string network = "prod") => new()
    {
        StackName = "usecase",
        DockerProjectName = projectName,
        NetworkName = network,
        PackageId = "usecase",
        PackageVersion = "1.0.0"
    };
}
