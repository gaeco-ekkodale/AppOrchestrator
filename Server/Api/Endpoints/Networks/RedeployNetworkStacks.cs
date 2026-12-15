// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Networks;

public class RedeployNetworkStacksRequest
{
    /// <summary>Name of the environment (from route).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The stacks to redeploy. Named explicitly rather than implied.</summary>
    public List<string> DockerProjectNames { get; set; } = [];

    /// <summary>
    /// Whether to redeploy stacks that are currently stopped, starting them in the process.
    ///
    /// Off by default, because <c>compose up -d</c> starts what it touches: a stack someone
    /// stopped on purpose must not come back up as a side effect of a variable change.
    /// </summary>
    public bool IncludeStopped { get; set; }

    /// <summary>
    /// Recreate containers even when compose sees no reason to. Rarely needed - a changed
    /// variable alters the config hash on its own - and only matters when a variable reaches
    /// the container purely through <c>env_file:</c>.
    /// </summary>
    public bool ForceRecreate { get; set; }

    /// <summary>
    /// Also delete the copies of this environment's variables that older clients wrote into
    /// each stack's own values.
    ///
    /// Off by default, and only ever removes a value that still matches the environment's -
    /// a stack that deliberately overrides a shared variable keeps its override.
    /// </summary>
    public bool StripSharedVariablesFromEnv { get; set; }
}

public class RedeployNetworkStacksRequestValidator : Validator<RedeployNetworkStacksRequest>
{
    /// <summary>
    /// An upper bound, because each entry becomes a queued compose run. Nothing sensible asks
    /// for more, and a runaway client should not be able to fill the queue in one request.
    /// </summary>
    public const int MaxStacks = 50;

    public RedeployNetworkStacksRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty();

        RuleFor(x => x.DockerProjectNames)
            .NotEmpty()
            .WithMessage("Name at least one stack to redeploy.")
            .Must(names => names.Count <= MaxStacks)
            .WithMessage($"At most {MaxStacks} stacks can be redeployed in one request.");
    }
}

/// <summary>One stack that was queued, and the operation to watch.</summary>
public class RedeployedStackDTO
{
    public string DockerProjectName { get; set; } = string.Empty;

    public Guid OperationId { get; set; }
}

/// <summary>One stack that was left out, and why.</summary>
public class SkippedStackDTO
{
    public string DockerProjectName { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    /// <summary>The operation that holds the stack, when that is why it was skipped.</summary>
    public OperationDTO? BlockingOperation { get; set; }
}

public class RedeployNetworkStacksResponse
{
    public IReadOnlyList<RedeployedStackDTO> Operations { get; set; } = [];

    /// <summary>
    /// Stacks that were asked for but not queued. Not an error: a stopped stack or one that is
    /// already busy is a normal outcome of asking for a whole environment at once, and failing
    /// the request over it would leave the caller unable to redeploy the rest.
    /// </summary>
    public IReadOnlyList<SkippedStackDTO> Skipped { get; set; } = [];
}

/// <summary>
/// Re-applies the environment's shared variables to stacks that are running without them.
///
/// Changing a shared variable changes nothing that is already running - containers keep the
/// environment they were started with. This is the step that closes that gap, and it is
/// explicit rather than automatic: redeploying restarts containers, which is not something to
/// do to a production environment because someone corrected a typo in a variable.
/// </summary>
public class RedeployNetworkStacks(
    INetworkRepository networkRepository,
    IDockerProjectService dockerProjectService,
    IOperationRegistry operationRegistry,
    IOperationLauncher launcher)
    : Endpoint<RedeployNetworkStacksRequest, RedeployNetworkStacksResponse>
{
    public override void Configure()
    {
        Post("networks/{name}/redeploy-stacks");
        Summary(s =>
        {
            s.Summary = "Redeploy stacks of an environment.";
            s.Description = "Queues one redeploy per named stack so it picks up the environment's current shared variables. Stopped stacks are skipped unless includeStopped is set, because compose up would start them. With stripSharedVariablesFromEnv, stale copies of those variables are removed from each stack's values first - only where the value still matches. Returns immediately; each entry carries the operation to watch.";
            s.Response<RedeployNetworkStacksResponse>(202, "The redeploys were accepted.");
            s.Response(400, "No stack named, too many stacks, or a stack is not in this environment.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "No such environment.");
        });
    }

    public override async Task HandleAsync(RedeployNetworkStacksRequest req, CancellationToken ct)
    {
        var network = await networkRepository.GetByNameAsync(req.Name, ct);
        if (network is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var byProject = network.Stacks.ToDictionary(s => s.DockerProjectName, StringComparer.Ordinal);

        // Checked against the environment as it is now, not as the client last saw it: a stack
        // that has since been moved elsewhere must not be redeployed by a stale page.
        var unknown = req.DockerProjectNames.Where(name => !byProject.ContainsKey(name)).ToList();
        if (unknown.Count > 0)
            ThrowError($"These stacks are not in '{req.Name}': {string.Join(", ", unknown)}.", 400);

        var snapshot = await dockerProjectService.GetAllProjectStatesAsync(ct);
        var latestOperations = operationRegistry.GetLatestByProject();

        var queued = new List<RedeployedStackDTO>();
        var skipped = new List<SkippedStackDTO>();

        foreach (var projectName in req.DockerProjectNames.Distinct(StringComparer.Ordinal))
        {
            var stack = byProject[projectName];

            var status = StackStatusEvaluator.Evaluate(
                snapshot.For(projectName), latestOperations.GetValueOrDefault(projectName));

            if (!req.IncludeStopped && !IsUp(status))
            {
                skipped.Add(new SkippedStackDTO
                {
                    DockerProjectName = projectName,
                    Reason = $"The stack is {status} and would be started by a redeploy."
                });

                continue;
            }

            try
            {
                var operation = await launcher.LaunchAsync(
                    OperationKind.RedeployStack,
                    projectName,
                    stack.StackName,
                    new RedeployStackCommand(
                        projectName, req.ForceRecreate, req.StripSharedVariablesFromEnv),
                    ct);

                queued.Add(new RedeployedStackDTO
                {
                    DockerProjectName = projectName,
                    OperationId = operation.Id
                });
            }
            catch (InvalidOperationException ex)
            {
                // Something else holds this stack. The rest of the environment can still go.
                skipped.Add(new SkippedStackDTO
                {
                    DockerProjectName = projectName,
                    Reason = ex.Message,
                    BlockingOperation = operationRegistry.GetActiveForProject(projectName)
                });
            }
        }

        await Send.ResponseAsync(
            new RedeployNetworkStacksResponse { Operations = queued, Skipped = skipped },
            StatusCodes.Status202Accepted,
            ct);
    }

    /// <summary>
    /// Whether a redeploy would re-apply a running stack rather than start a stopped one.
    /// </summary>
    private static bool IsUp(StackStatus status) =>
        status is StackStatus.Running
            or StackStatus.Healthy
            or StackStatus.Unhealthy
            or StackStatus.Partial
            or StackStatus.Starting;
}
