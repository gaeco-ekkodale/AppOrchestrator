// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json.Serialization;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Blueprints;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BlueprintAction
{
    Install,
    Update,
    Unchanged
}

/// <summary>What a run will do with one package.</summary>
public sealed record PlannedApp
{
    public required int Step { get; init; }
    public required string StackName { get; init; }
    public required string ProjectName { get; init; }
    public required string PackageId { get; init; }
    public required BlueprintAction Action { get; init; }
    public string? FromVersion { get; init; }
    public required string ToVersion { get; init; }

    /// <summary>Whether the stack's values change.</summary>
    public bool ValuesChange { get; init; }

    public bool Protected { get; init; }

    /// <summary>Why this package cannot be applied; empty when it can.</summary>
    public required IReadOnlyList<string> Problems { get; init; }

    [JsonIgnore] public AppRegistry? Registry { get; init; }
    [JsonIgnore] public Stack? Existing { get; init; }

    /// <summary>Values to apply, secrets included; <c>null</c> keeps the current ones.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, string>? Values { get; init; }

    [JsonIgnore] public bool VersionChanges => FromVersion is not null && FromVersion != ToVersion;
}

/// <summary>A blueprint reckoned against what runs. Changes nothing.</summary>
public sealed record BlueprintPlan
{
    public required string ProjectName { get; init; }
    public required string NetworkName { get; init; }
    public required IReadOnlyList<PlannedApp> Apps { get; init; }

    /// <summary>Stacks of the project that the blueprint no longer lists. Removed only with prune.</summary>
    public required IReadOnlyList<string> NotInBlueprint { get; init; }

    /// <summary>Problems that concern the whole blueprint.</summary>
    public required IReadOnlyList<string> Problems { get; init; }

    public bool CanRun => Problems.Count == 0 && Apps.All(a => a.Problems.Count == 0);

    public bool NothingToDo => Apps.All(a => a.Action == BlueprintAction.Unchanged);
}

public interface IBlueprintPlanner
{
    Task<BlueprintPlan> PlanAsync(
        string projectName, Blueprint blueprint,
        IReadOnlyDictionary<string, Dictionary<string, string>> secrets,
        CancellationToken ct = default);
}

/// <inheritdoc cref="IBlueprintPlanner"/>
public class BlueprintPlanner(
    IProjectRepository projectRepository,
    INetworkRepository networkRepository,
    IStackRepository stackRepository,
    IAppRegistryRepository registryRepository,
    IStackValuesService stackValues,
    IVersionRulesCheck versionRules,
    IValuesCompletenessCheck completeness)
    : IBlueprintPlanner
{
    public async Task<BlueprintPlan> PlanAsync(
        string projectName, Blueprint blueprint,
        IReadOnlyDictionary<string, Dictionary<string, string>> secrets,
        CancellationToken ct = default)
    {
        var problems = new List<string>();

        if (!string.Equals(blueprint.Name, projectName, StringComparison.Ordinal))
            problems.Add($"The blueprint is for project '{blueprint.Name}', not '{projectName}'.");

        var project = await projectRepository.GetAsync(projectName, ct);
        if (project is not null && project.NetworkName != blueprint.Network)
            problems.Add($"Project '{projectName}' lives in environment '{project.NetworkName}', the blueprint names '{blueprint.Network}'.");

        var network = await networkRepository.GetByNameAsync(blueprint.Network, ct);
        if (network is null)
            problems.Add($"Environment '{blueprint.Network}' does not exist.");

        var registries = await registryRepository.ListAsync(ct);
        var apps = new List<PlannedApp>();

        for (var step = 0; step < blueprint.Steps.Count; step++)
        foreach (var app in blueprint.Steps[step].Apps)
            apps.Add(await PlanAppAsync(projectName, step, app, blueprint.Network, network, registries,
                secrets.TryGetValue(app.EffectiveStackName, out var given) ? given : null, ct));

        var planned = apps.Select(a => a.ProjectName).ToHashSet(StringComparer.Ordinal);
        var notInBlueprint = (await stackRepository.ListAsync(ct))
            .Where(s => s.BlueprintProject == projectName && !planned.Contains(s.DockerProjectName))
            .Select(s => s.DockerProjectName)
            .ToList();

        return new BlueprintPlan
        {
            ProjectName = projectName,
            NetworkName = blueprint.Network,
            Apps = apps,
            NotInBlueprint = notInBlueprint,
            Problems = problems
        };
    }

    private async Task<PlannedApp> PlanAppAsync(
        string projectName, int step, BlueprintApp app, string networkName, Network? network, List<AppRegistry> registries,
        Dictionary<string, string>? secrets, CancellationToken ct)
    {
        var problems = new List<string>();
        var stackName = app.EffectiveStackName;
        var stackProject = ProjectName.FromStackName(stackName, networkName);

        var registry = registries.FirstOrDefault(r => SameUrl(r.BaseUrl, app.RegistryUrl));
        if (registry is null)
            problems.Add($"Registry '{app.RegistryUrl}' is not registered here.");

        var existing = await stackRepository.GetAsync(stackProject, ct);
        string? fromVersion = null;
        IReadOnlyDictionary<string, string>? values;
        var valuesChange = false;

        if (existing is not null)
        {
            if (existing.BlueprintProject is { } owner && owner != projectName)
                problems.Add($"Stack '{stackProject}' belongs to project '{owner}'.");

            if (existing is not RegistryStack registryStack || registryStack.PackageId != app.PackageId)
                problems.Add($"Stack '{stackProject}' is not an installation of package '{app.PackageId}'.");
            else
                fromVersion = registryStack.PackageVersion;

            if (app.Env is not null || secrets is not null)
            {
                var current = await stackValues.GetCurrentAsync(existing, ct);
                var next = new Dictionary<string, string>(current);
                foreach (var (k, v) in app.Env ?? []) next[k] = v;
                foreach (var (k, v) in secrets ?? []) next[k] = v;

                valuesChange = next.Count != current.Count || next.Any(p => !current.TryGetValue(p.Key, out var c) || c != p.Value);
                values = valuesChange ? next : null;
            }
            else
            {
                values = null;
            }
        }
        else
        {
            var initial = new Dictionary<string, string>(app.Env ?? []);
            foreach (var (k, v) in secrets ?? []) initial[k] = v;
            values = initial;
        }

        var action = existing is null ? BlueprintAction.Install
            : fromVersion != app.Version || valuesChange ? BlueprintAction.Update
            : BlueprintAction.Unchanged;

        if (problems.Count == 0 && network is not null && registry is not null && action != BlueprintAction.Unchanged)
        {
            if (existing is null || fromVersion != app.Version)
            {
                if (await versionRules.FindViolationAsync(network, registry, app.PackageId, app.Version, fromVersion, ct) is { } rule)
                    problems.Add(rule);
            }

            var valueProblems = existing is null
                ? await completeness.CheckAsync(registry, app.PackageId, app.Version, values!, network.Name, ct)
                : await completeness.CheckAsync(existing, fromVersion != app.Version ? app.Version : null, values, network.Name, ct);
            if (valueProblems.HasProblems)
                problems.Add(MissingValues.Describe(stackName, valueProblems));
        }

        return new PlannedApp
        {
            Step = step,
            StackName = stackName,
            ProjectName = stackProject,
            PackageId = app.PackageId,
            Action = action,
            FromVersion = fromVersion,
            ToVersion = app.Version,
            ValuesChange = valuesChange,
            Protected = app.Protected,
            Problems = problems,
            Registry = registry,
            Existing = existing,
            Values = values
        };
    }

    private static bool SameUrl(string a, string b)
        => string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
