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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;

/// <summary>Renews the credentials the lifecycle hooks hand out, then redeploys the stack with them.</summary>
public sealed class RenewCredentialsHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    DeploymentTransaction transaction,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<RenewCredentialsCommand>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(
        RenewCredentialsCommand command, IOperationContext context, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(command.ProjectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{command.ProjectName}' was not found.");

        context.Report("Renewing credentials");
        await transaction.RenewCredentialsAsync(stack, ct);

        context.Report("Redeploying with the new credentials");
        await deployment.RedeployAsync(command.ProjectName, forceRecreate: false, new OperationLogProgress(context), ct);
        await transaction.CommitAsync(command.ProjectName);

        await lifecycle.AfterDeployAsync(
            stack.NetworkName, stack.DockerProjectName, stack.StackName,
            StackLifecycleTrigger.Redeployed, context, ct, StackPackage.PackageIdOf(stack));

        return _mapper.FromEntity(stack);
    }
}

/// <summary>
/// Redeploys the stacks an interrupted operation left open. The lifecycle hooks see the
/// interrupted operation's id again, so what they prepared is reused rather than repeated.
/// </summary>
public sealed class ResumeDeploymentHandler(
    IStackDeploymentService deployment,
    IStackRepository stackRepository,
    IOpenDeploymentRepository openDeployments,
    ICurrentOperation currentOperation,
    DeploymentTransaction transaction,
    StackLifecycleDispatcher lifecycle)
    : IOperationHandler<ResumeDeploymentCommand>
{
    public async Task<StackDTO?> HandleAsync(
        ResumeDeploymentCommand command, IOperationContext context, CancellationToken ct)
    {
        var open = await openDeployments.ListByOperationAsync(command.InterruptedOperationId, ct);
        if (open.Count == 0)
            throw new InvalidOperationException("The interrupted operation left no deployment to retry.");

        currentOperation.Enter(context, open[0].DeploymentId);

        foreach (var entry in open)
        {
            context.Report($"Deploying {entry.StackName}");
            await deployment.RedeployAsync(entry.ProjectName, forceRecreate: false, new OperationLogProgress(context), ct);
        }

        foreach (var entry in open)
        {
            await transaction.CommitAsync(entry.ProjectName);

            var stack = await stackRepository.GetAsync(entry.ProjectName, ct);
            if (stack is not null)
                await lifecycle.AfterDeployAsync(
                    stack.NetworkName, stack.DockerProjectName, stack.StackName,
                    StackLifecycleTrigger.Redeployed, context, ct, StackPackage.PackageIdOf(stack));
        }

        return null;
    }
}
