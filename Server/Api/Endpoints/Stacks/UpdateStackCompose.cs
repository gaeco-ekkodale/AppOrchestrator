// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public class UpdateStackComposeRequest : StackRouteParams
{
    public string ComposeContent { get; set; } = string.Empty;

    public Dictionary<string, string> EnvConfig { get; set; } = [];
}

public class UpdateStackComposeRequestValidator : Validator<UpdateStackComposeRequest>
{
    public UpdateStackComposeRequestValidator()
    {
        RuleFor(x => x.ComposeContent).NotEmpty().WithMessage("Compose content must not be empty.");
        RuleFor(x => x.EnvConfig).Must(env => env.All(kv => !string.IsNullOrWhiteSpace(kv.Key)))
            .WithMessage("EnvConfig keys must be non-empty strings.")
            .Must(env => env.All(kv => kv.Key.Length <= 100))
            .WithMessage("EnvConfig keys must be at most 100 characters long.")
            .Must(env => env.All(kv => kv.Value.Length <= 500))
            .WithMessage("EnvConfig values must be at most 500 characters long.");
    }
}

/// <summary>
/// Queues a replacement of a custom stack's compose file and environment.
/// </summary>
public class UpdateStackComposeEndpoint(
    IOperationLauncher launcher,
    IStackRepository stackRepository)
    : OperationEndpoint<UpdateStackComposeRequest>
{
    public override void Configure()
    {
        Put("stacks/{projectName}/compose");
        Summary(s =>
        {
            s.Summary = "Update compose and env for stack.";
            s.Description = "Queues writing a new docker-compose.yml and values for a custom stack and re-applying it, with a workspace backup taken first. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.";
            s.Response<OperationDTO>(202, "Update was accepted. The Location header points at the operation.");
            s.Response(400, "Invalid payload, or the stack is registry-managed.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "No managed stack exists for the provided project name.");
            s.Response(409, "Another operation is already running for this stack.");
        });
    }

    public override async Task HandleAsync(UpdateStackComposeRequest req, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(req.ProjectName, ct);
        if (stack is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        // A registry stack's compose file comes from its package; editing it here would be
        // silently overwritten by the next version update.
        if (stack is RegistryStack)
        {
            ThrowError(
                "This stack is linked to a registry. Use a version update instead of editing its compose file.",
                400);
        }

        var operation = await launcher.LaunchAsync(
            OperationKind.UpdateStackCompose,
            stack.DockerProjectName,
            stack.StackName,
            new UpdateStackComposeCommandEnvelope(
                stack.DockerProjectName,
                new UpdateStackComposeCommand(req.ProjectName, req.ComposeContent, req.EnvConfig)),
            ct);

        await SendOperationAcceptedAsync(operation, ct);
    }
}
