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
using Gaeco.AppOrchestrator.Domain.Repositories;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public class CreateCustomStackRequest
{
    public string StackName { get; set; } = string.Empty;
    public string ComposeContent { get; set; } = string.Empty;
    public Dictionary<string, string> EnvConfig { get; set; } = [];

    /// <summary>
    /// The orchestrator-managed network this stack is deployed into. Required: it is part of
    /// the derived project name and is injected as <c>NETWORK_NAME</c> into every compose run.
    /// </summary>
    public string NetworkName { get; set; } = string.Empty;
}

public class CreateCustomStackRequestValidator : Validator<CreateCustomStackRequest>
{
    public CreateCustomStackRequestValidator()
    {
        RuleFor(x => x.StackName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NetworkName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ComposeContent).NotEmpty();
        RuleFor(x => x.EnvConfig)
            .Must(env => env.All(kv => !string.IsNullOrWhiteSpace(kv.Key)))
            .WithMessage("EnvConfig keys must be non-empty strings.")
            .Must(env => env.All(kv => kv.Key.Length <= 100))
            .WithMessage("EnvConfig keys must be at most 100 characters long.")
            .Must(env => env.All(kv => kv.Value.Length <= 500))
            .WithMessage("EnvConfig values must be at most 500 characters long.");
    }
}

/// <summary>
/// Deploys a stack from a raw docker-compose.yml pasted by the user (no AppRegistry required).
///
/// Like <see cref="CreateStack"/>, the name conflict is answered in the request and the stack
/// row is written before any Docker work is queued, so a deployment that fails still leaves a
/// stack the user can open, read the error on, and edit.
/// </summary>
public class CreateCustomStack(
    IStackDeploymentService stackDeploymentService,
    IOperationLauncher launcher,
    INetworkRepository networkRepository)
    : OperationEndpoint<CreateCustomStackRequest>
{
    public override void Configure()
    {
        Post("stacks/custom");
        Summary(s =>
        {
            s.Summary = "Deploy stack from custom compose.";
            s.Description = "Reserves the stack and queues a deployment from raw docker-compose content supplied by the client. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.";
            s.Response<OperationDTO>(202, "Deployment was accepted. The Location header points at the operation.");
            s.Response(400, "Request payload validation failed, or the environment does not exist.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "Another stack already uses the same derived project name.");
        });
    }

    public override async Task HandleAsync(CreateCustomStackRequest req, CancellationToken ct)
    {
        // Answered here rather than in the queue: an unknown environment would otherwise
        // surface as a foreign key violation halfway through the deployment.
        if (await networkRepository.GetByNameAsync(req.NetworkName, ct) is null)
            ThrowError($"Environment '{req.NetworkName}' does not exist.", 400);

        var command = new CreateCustomStackCommand(
            req.StackName, req.ComposeContent, req.EnvConfig, req.NetworkName);

        var stack = await stackDeploymentService.ReserveCustomAsync(command, ct);

        var operation = await launcher.LaunchAsync(
            OperationKind.CreateCustomStack,
            stack.DockerProjectName,
            stack.StackName,
            new ProvisionCustomStackCommand(stack.DockerProjectName, command),
            ct);

        await SendOperationAcceptedAsync(operation, ct);
    }
}
