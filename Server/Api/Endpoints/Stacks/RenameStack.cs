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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks;

public record RenameStackCommand(string ProjectName, string NewProjectName) : IOperationCommand;

/// <summary>Gives a stack its new id and starts it under it, if it was running.</summary>
public sealed class RenameStackHandler(
    IStackRepository stackRepository,
    IStackRenamer renamer,
    IDockerProjectService docker,
    IComposeOperationExecutor composeExecutor,
    IFileService fileService)
    : IOperationHandler<RenameStackCommand>
{
    private readonly StackMapper _mapper = new();

    public async Task<StackDTO?> HandleAsync(RenameStackCommand command, IOperationContext context, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(command.ProjectName, ct)
            ?? throw new KeyNotFoundException($"Stack '{command.ProjectName}' was not found.");

        var wasRunning = (await docker.GetAllProjectStatesAsync(ct)).For(command.ProjectName).RunningCount > 0;

        context.Report("Renaming");
        await renamer.RenameAsync(stack, command.NewProjectName, ct);

        if (wasRunning)
        {
            context.Report("Starting under the new name");
            await composeExecutor.ExecuteUpAsync(
                fileService.GetInternalWorkspacePath(command.NewProjectName), command.NewProjectName,
                stack.NetworkName ?? "", "up -d (rename)", progress: new OperationLogProgress(context), ct: ct);
        }

        return _mapper.FromEntity(stack);
    }
}

public class RenameStackRequest : StackRouteParams
{
    /// <summary>The new name; the id becomes <c>orch-{environment}-{name}</c>.</summary>
    public string Name { get; set; } = string.Empty;
}

public class RenameStackRequestValidator : StackRouteValidator<RenameStackRequest>
{
    public RenameStackRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
    }
}

/// <summary>
/// Gives a stack a new id. The display name is changed with an update and needs no rename;
/// this changes the Docker project name and everything that hangs on it.
/// </summary>
public class RenameStack(IOperationLauncher launcher, IStackRepository stackRepository)
    : OperationEndpoint<RenameStackRequest>
{
    public override void Configure()
    {
        Post("stacks/{projectName}/rename");
        Summary(s =>
        {
            s.Summary = "Rename a stack's id.";
            s.Description = "Moves the workspace with its data, the backups and the operation history to the new project name. The containers are recreated under the new name, so anything that depends on the name (e.g. Traefik routers built from STACK_NAME) changes with it, and the stack is briefly down.";
            s.Response<OperationDTO>(202, "The rename was accepted.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "No managed stack exists for the provided project name.");
            s.Response(409, "The new name is taken, or another operation is running.");
        });
    }

    public override async Task HandleAsync(RenameStackRequest req, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(req.ProjectName, ct);
        if (stack is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var newProjectName = ProjectName.FromStackName(req.Name, stack.NetworkName ?? "");
        if (newProjectName == stack.DockerProjectName)
            ThrowError("That is already the stack's name.", 400);
        if (await stackRepository.GetAsync(newProjectName, ct) is not null)
            ThrowError($"A stack '{newProjectName}' already exists.", 409);

        var operation = await launcher.LaunchAsync(
            OperationKind.RenameStack, stack.DockerProjectName, stack.StackName,
            new RenameStackCommand(stack.DockerProjectName, newProjectName), ct, [newProjectName]);
        await SendOperationAcceptedAsync(operation, ct);
    }
}
