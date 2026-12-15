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
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public class CreateStackRequest
{
    public string StackName { get; set; } = string.Empty;
    public Guid RegistryId { get; set; }
    public string PackageId { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public Dictionary<string, string> EnvConfig { get; set; } = [];
    public string NetworkName { get; set; } = string.Empty;
}

public class CreateStackRequestValidator : Validator<CreateStackRequest>
{
    public CreateStackRequestValidator()
    {
        RuleFor(x => x.StackName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.PackageId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Version).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EnvConfig)
            .Must(env => env.All(kv => !string.IsNullOrWhiteSpace(kv.Key)))
            .WithMessage("EnvConfig keys must be non-empty strings.")
            .Must(env => env.All(kv => kv.Key.Length <= 100))
            .WithMessage("EnvConfig keys must be at most 100 characters long.")
            .Must(env => env.All(kv => kv.Value.Length <= 500))
            .WithMessage("EnvConfig values must be at most 500 characters long.");
        RuleFor(x => x.NetworkName).NotEmpty().MaximumLength(100);
    }
}

/// <summary>
/// Deploys an application from an AppRegistry.
///
/// Two phases. Everything that can be answered without Docker happens in the request:
/// the release channel check, the registry lookup and the name conflict, so a mistake is a
/// 400/404/409 the caller sees straight away. The stack row is then written, and only the
/// slow work — downloading the package, writing the workspace, running compose — is queued.
///
/// Writing the row first is deliberate. It is what makes a failed first deployment visible in
/// the stack list, inspectable and deletable, instead of leaving containers and a workspace
/// behind that no API can reach.
/// </summary>
public class CreateStack(
    IStackDeploymentService stackDeploymentService,
    IOperationLauncher launcher,
    INetworkRepository networkRepository,
    IAppRegistryRepository registryRepository,
    IValuesCompletenessCheck completeness,
    IVersionRulesCheck versionRules)
    : OperationEndpoint<CreateStackRequest>
{
    public override void Configure()
    {
        Post("stacks");
        Summary(s =>
        {
            s.Summary = "Deploy stack from registry package.";
            s.Description = "Validates the request, reserves the stack, and queues the deployment. Returns immediately; the Location header points at the operation, whose event stream carries the compose output live.";
            s.Response<OperationDTO>(202, "Deployment was accepted. The Location header points at the operation.");
            s.Response(400, "Request payload validation failed, the version is outside the network's release channel, or a required value is missing.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "Referenced registry does not exist.");
            s.Response(409, "Another stack already uses the same derived project name.");
        });
    }

    public override async Task HandleAsync(CreateStackRequest req, CancellationToken ct)
    {
        await EnsureEnvironmentAcceptsVersionAsync(req, ct);

        var registry = await registryRepository.GetByIdAsync(req.RegistryId, ct);
        if (registry is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var network = (await networkRepository.GetByNameAsync(req.NetworkName, ct))!;
        if (await versionRules.FindViolationAsync(network, registry, req.PackageId, req.Version, null, ct) is { } rule)
            ThrowError(rule, 400);

        var problems = await completeness.CheckAsync(
            registry, req.PackageId, req.Version, req.EnvConfig, req.NetworkName, ct);
        if (problems.HasProblems)
            ThrowError(MissingValues.Describe(req.PackageId, problems), 400);

        var command = new CreateStackFromRegistryCommand(
            req.StackName,
            req.RegistryId,
            req.PackageId,
            req.Version,
            req.EnvConfig,
            req.NetworkName);

        Domain.Models.Stack stack;
        try
        {
            stack = await stackDeploymentService.ReserveFromRegistryAsync(command, ct);
        }
        catch (KeyNotFoundException)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var operation = await launcher.LaunchAsync(
            OperationKind.CreateStack,
            stack.DockerProjectName,
            stack.StackName,
            new ProvisionRegistryStackCommand(stack.DockerProjectName, command),
            ct);

        await SendOperationAcceptedAsync(operation, ct);
    }

    /// <summary>
    /// Refuses an unknown environment, and a version its release channel does not allow.
    ///
    /// Both here rather than in the queue: a typo in the environment name would otherwise
    /// surface as a foreign key violation halfway through a deployment, and a wrong version as
    /// a failed operation seconds later. Neither is an answer anyone can act on.
    /// </summary>
    private async Task EnsureEnvironmentAcceptsVersionAsync(CreateStackRequest req, CancellationToken ct)
    {
        var network = await networkRepository.GetByNameAsync(req.NetworkName, ct);
        if (network is null)
            ThrowError($"Environment '{req.NetworkName}' does not exist.", 400);

        if (VersionCheck.DescribeViolation(network, req.Version, req.NetworkName) is { } violation)
            ThrowError(violation, 400);
    }
}
