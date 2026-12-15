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
using System.Text.RegularExpressions;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Blueprints;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Projects;

public record ApplyBlueprintCommand(
    string ProjectName,
    string BlueprintYaml,
    IReadOnlyDictionary<string, Dictionary<string, string>> Secrets,
    bool Prune) : IOperationCommand;

/// <summary>Plans the blueprint again - the state may have moved since the request - and runs it.</summary>
public sealed class ApplyBlueprintHandler(IBlueprintPlanner planner, IBlueprintRunner runner)
    : IOperationHandler<ApplyBlueprintCommand>
{
    public async Task<StackDTO?> HandleAsync(ApplyBlueprintCommand command, IOperationContext context, CancellationToken ct)
    {
        var plan = await planner.PlanAsync(command.ProjectName, BlueprintFormat.Parse(command.BlueprintYaml), command.Secrets, ct);
        if (!plan.CanRun)
            throw new InvalidOperationException(ProjectEndpointRules.Describe(plan));

        await runner.RunAsync(plan, command.BlueprintYaml, command.Prune, context, ct);
        return null;
    }
}

public class ProjectRouteParams
{
    [BindFrom("name")]
    public string Name { get; set; } = string.Empty;
}

public static partial class ProjectEndpointRules
{
    public static string Key(string projectName) => $"project-{projectName}";

    public static bool IsValidName(string name) => !string.IsNullOrEmpty(name) && name.Length <= 100 && NamePattern().IsMatch(name);

    public static string Describe(BlueprintPlan plan)
        => string.Join(" ", plan.Problems.Concat(plan.Apps.SelectMany(a => a.Problems)));

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex NamePattern();
}

public class BlueprintRequest : ProjectRouteParams
{
    /// <summary>The blueprint as YAML, as the file holds it.</summary>
    public string Blueprint { get; set; } = string.Empty;

    /// <summary>Secrets per stack name; never part of the blueprint.</summary>
    public Dictionary<string, Dictionary<string, string>> Secrets { get; set; } = [];
}

public class BlueprintRequestValidator : Validator<BlueprintRequest>
{
    public BlueprintRequestValidator()
    {
        RuleFor(x => x.Name).Must(ProjectEndpointRules.IsValidName).WithMessage("Project names are lower-case letters, digits and hyphens.");
        RuleFor(x => x.Blueprint).NotEmpty();
    }
}

/// <summary>Reckons a blueprint against what runs, without changing anything.</summary>
public class PlanBlueprint(IBlueprintPlanner planner)
    : Endpoint<BlueprintRequest, BlueprintPlan>
{
    public override void Configure()
    {
        Post("projects/{name}/plan");
        Summary(s =>
        {
            s.Summary = "Plan a blueprint.";
            s.Description = "Says per package whether it would be installed, updated or left alone, which problems stand in the way (registry, ownership, version rules, missing values), and which stacks of the project the blueprint no longer lists.";
            s.Response<BlueprintPlan>(200, "The plan.");
            s.Response(400, "The blueprint is not valid.");
            s.Response(401, "The caller is not authenticated.");
        });
    }

    public override async Task HandleAsync(BlueprintRequest req, CancellationToken ct)
    {
        Blueprint blueprint;
        try
        {
            blueprint = BlueprintFormat.Parse(req.Blueprint);
        }
        catch (FormatException ex)
        {
            ThrowError(ex.Message, 400);
            return;
        }

        await Send.OkAsync(await planner.PlanAsync(req.Name, blueprint, req.Secrets, ct), ct);
    }
}

public class ApplyBlueprintRequest : BlueprintRequest
{
    /// <summary>Also remove stacks of the project that the blueprint no longer lists (after a backup).</summary>
    public bool Prune { get; set; }
}

public class ApplyBlueprintRequestValidator : Validator<ApplyBlueprintRequest>
{
    public ApplyBlueprintRequestValidator()
    {
        RuleFor(x => x.Name).Must(ProjectEndpointRules.IsValidName).WithMessage("Project names are lower-case letters, digits and hyphens.");
        RuleFor(x => x.Blueprint).NotEmpty();
    }
}

/// <summary>Applies a blueprint as one transaction.</summary>
public class ApplyBlueprint(IOperationLauncher launcher, IBlueprintPlanner planner)
    : OperationEndpoint<ApplyBlueprintRequest>
{
    public override void Configure()
    {
        Post("projects/{name}/runs");
        Summary(s =>
        {
            s.Summary = "Apply a blueprint.";
            s.Description = "Installs and updates the packages of the blueprint, step by step, packages in a step side by side. Every stack that changes is backed up first; if one package fails, new stacks are removed and updated ones restored. Unchanged packages are left alone. Stacks the blueprint no longer lists are only reported, unless prune is set.";
            s.Response<OperationDTO>(202, "The run was accepted.");
            s.Response(400, "The blueprint is not valid, or the plan has problems; the message lists them.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "An operation is running on a stack the run touches.");
        });
    }

    public override async Task HandleAsync(ApplyBlueprintRequest req, CancellationToken ct)
    {
        Blueprint blueprint;
        try
        {
            blueprint = BlueprintFormat.Parse(req.Blueprint);
        }
        catch (FormatException ex)
        {
            ThrowError(ex.Message, 400);
            return;
        }

        var plan = await planner.PlanAsync(req.Name, blueprint, req.Secrets, ct);
        if (!plan.CanRun)
            ThrowError(ProjectEndpointRules.Describe(plan), 400);

        var claims = plan.Apps.Select(a => a.ProjectName).Concat(req.Prune ? plan.NotInBlueprint : []).ToList();
        var operation = await launcher.LaunchAsync(
            OperationKind.ApplyBlueprint, ProjectEndpointRules.Key(req.Name), req.Name,
            new ApplyBlueprintCommand(req.Name, req.Blueprint, req.Secrets, req.Prune), ct, claims);
        await SendOperationAcceptedAsync(operation, ct);
    }
}

public class ProjectDTO
{
    public string Name { get; set; } = string.Empty;
    public string NetworkName { get; set; } = string.Empty;

    /// <summary>The blueprint last applied successfully.</summary>
    public string? Blueprint { get; set; }

    /// <summary>Project names of the stacks the project owns.</summary>
    public List<string> Stacks { get; set; } = [];

    public DateTime UpdatedAt { get; set; }
}

/// <summary>Lists the projects.</summary>
public class ListProjects(IProjectRepository projects, IStackRepository stacks)
    : EndpointWithoutRequest<List<ProjectDTO>>
{
    public override void Configure()
    {
        Get("projects");
        Summary(s => s.Summary = "List projects.");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var all = await stacks.ListAsync(ct);
        await Send.OkAsync((await projects.ListAsync(ct)).Select(p => ProjectEndpointRules.ToDto(p, all)).ToList(), ct);
    }
}

/// <summary>One project with its stacks and the blueprint last applied.</summary>
public class GetProject(IProjectRepository projects, IStackRepository stacks)
    : Endpoint<ProjectRouteParams, ProjectDTO>
{
    public override void Configure()
    {
        Get("projects/{name}");
        Summary(s =>
        {
            s.Summary = "Get a project.";
            s.Response<ProjectDTO>(200, "The project.");
            s.Response(404, "There is no such project.");
        });
    }

    public override async Task HandleAsync(ProjectRouteParams req, CancellationToken ct)
    {
        var project = await projects.GetAsync(req.Name, ct);
        if (project is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(ProjectEndpointRules.ToDto(project, await stacks.ListAsync(ct)), ct);
    }
}

/// <summary>What actually runs, written as a blueprint (without secrets).</summary>
public class ExportProjectBlueprint(IProjectRepository projects, IStackRepository stacks, IStackValuesService stackValues)
    : Endpoint<ProjectRouteParams>
{
    public override void Configure()
    {
        Get("projects/{name}/blueprint");
        Description(x => x.Accepts<ProjectRouteParams>().Produces(200, contentType: "text/yaml"));
        Summary(s =>
        {
            s.Summary = "Export a project as blueprint.";
            s.Description = "The steps of the last applied blueprint, with the versions and values that actually run. Stacks of the project that the blueprint does not list come last. Secrets are not included.";
            s.Response(200, "The blueprint as YAML.");
            s.Response(404, "There is no such project.");
        });
    }

    public override async Task HandleAsync(ProjectRouteParams req, CancellationToken ct)
    {
        var project = await projects.GetAsync(req.Name, ct);
        if (project is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var owned = (await stacks.ListAsync(ct)).Where(s => s.BlueprintProject == project.Name).OfType<RegistryStack>().ToList();
        var listed = project.Blueprint is null ? [] : BlueprintFormat.Parse(project.Blueprint).Steps;

        var steps = new List<BlueprintStep>();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in listed)
        {
            var apps = new List<BlueprintApp>();
            foreach (var app in step.Apps)
            {
                var stack = owned.FirstOrDefault(s => s.DockerProjectName == Shared.Utils.ProjectName.FromStackName(app.EffectiveStackName, project.NetworkName));
                if (stack is null) continue;
                covered.Add(stack.DockerProjectName);
                apps.Add(await AsAppAsync(stack, app.StackName, ct));
            }
            if (apps.Count > 0) steps.Add(new BlueprintStep(apps));
        }

        var rest = new List<BlueprintApp>();
        foreach (var stack in owned.Where(s => !covered.Contains(s.DockerProjectName)))
            rest.Add(await AsAppAsync(stack, stack.StackName, ct));
        if (rest.Count > 0) steps.Add(new BlueprintStep(rest));

        await Send.StringAsync(BlueprintFormat.Write(new Blueprint(project.Name, project.NetworkName, steps)), contentType: "text/yaml", cancellation: ct);
    }

    private async Task<BlueprintApp> AsAppAsync(RegistryStack stack, string? stackName, CancellationToken ct) => new()
    {
        RegistryUrl = stack.AppRegistry.BaseUrl,
        PackageId = stack.PackageId,
        Version = stack.PackageVersion,
        StackName = stackName,
        Env = (await stackValues.GetViewAsync(stack, ct)).Values,
        Protected = stack.IsProtected
    };
}

public class BlueprintRunRouteParams : ProjectRouteParams
{
    [BindFrom("runId")]
    public Guid RunId { get; set; }
}

public class BlueprintRunDTO
{
    public Guid Id { get; set; }
    public string ProjectName { get; set; } = string.Empty;

    /// <summary><c>Running</c>, <c>Succeeded</c>, <c>RolledBack</c>, <c>RollbackFailed</c> or <c>Interrupted</c>.</summary>
    public string Status { get; set; } = string.Empty;

    public Guid OperationId { get; set; }
    public List<BlueprintRunItem> Items { get; set; } = [];
    public string? Error { get; set; }
    public string? StartedBy { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}

/// <summary>One run of a blueprint: what happened to each package.</summary>
public class GetBlueprintRun(IBlueprintRunRepository runs, IOperationRegistry registry, IOperationRecordRepository records)
    : Endpoint<BlueprintRunRouteParams, BlueprintRunDTO>
{
    public override void Configure()
    {
        Get("projects/{name}/runs/{runId}");
        Summary(s =>
        {
            s.Summary = "Get a blueprint run.";
            s.Response<BlueprintRunDTO>(200, "The run.");
            s.Response(404, "There is no such run.");
        });
    }

    public override async Task HandleAsync(BlueprintRunRouteParams req, CancellationToken ct)
    {
        var run = await runs.GetAsync(req.RunId, ct);
        if (run is null || run.ProjectName != req.Name)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(await ProjectEndpointRules.ToDtoAsync(run, registry, records, ct), ct);
    }
}

/// <summary>The runs of a project, newest first.</summary>
public class ListBlueprintRuns(IBlueprintRunRepository runs, IOperationRegistry registry, IOperationRecordRepository records)
    : Endpoint<ProjectRouteParams, List<BlueprintRunDTO>>
{
    public override void Configure()
    {
        Get("projects/{name}/runs");
        Summary(s => s.Summary = "List the blueprint runs of a project.");
    }

    public override async Task HandleAsync(ProjectRouteParams req, CancellationToken ct)
    {
        var result = new List<BlueprintRunDTO>();
        foreach (var run in await runs.ListForProjectAsync(req.Name, 50, ct))
            result.Add(await ProjectEndpointRules.ToDtoAsync(run, registry, records, ct));
        await Send.OkAsync(result, ct);
    }
}

public static partial class ProjectEndpointRules
{
    public static ProjectDTO ToDto(Project project, IEnumerable<Stack> stacks) => new()
    {
        Name = project.Name,
        NetworkName = project.NetworkName,
        Blueprint = project.Blueprint,
        Stacks = stacks.Where(s => s.BlueprintProject == project.Name).Select(s => s.DockerProjectName).ToList(),
        UpdatedAt = project.UpdatedAt
    };

    /// <summary>A run still marked as running whose operation a restart interrupted reads as interrupted.</summary>
    public static async Task<BlueprintRunDTO> ToDtoAsync(
        BlueprintRun run, IOperationRegistry registry, IOperationRecordRepository records, CancellationToken ct)
    {
        var status = run.Status;
        if (status == "Running")
        {
            var state = registry.Get(run.OperationId)?.State
                ?? (await records.GetAsync(run.OperationId, ct) is { } record && Enum.TryParse<OperationState>(record.State, out var stored) ? stored : (OperationState?)null);
            if (state == OperationState.Interrupted)
                status = "Interrupted";
        }

        return new BlueprintRunDTO
        {
            Id = run.Id,
            ProjectName = run.ProjectName,
            Status = status,
            OperationId = run.OperationId,
            Items = JsonSerializer.Deserialize<List<BlueprintRunItem>>(run.Items, BlueprintRunner.Json) ?? [],
            Error = run.Error,
            StartedBy = run.StartedBy,
            StartedAt = run.StartedAt,
            FinishedAt = run.FinishedAt
        };
    }
}
