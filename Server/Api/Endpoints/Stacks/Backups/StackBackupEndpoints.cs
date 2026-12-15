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
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks.Backups;

public class StackBackupRouteParams : StackRouteParams
{
    [BindFrom("backupId")]
    public string BackupId { get; set; } = string.Empty;
}

public class StackBackupRouteParamsValidator : StackRouteValidator<StackBackupRouteParams>
{
    public StackBackupRouteParamsValidator()
    {
        RuleFor(x => x.BackupId)
            .Must(id => { try { BackupStore.EnsureValidId(id); return true; } catch (ArgumentException) { return false; } })
            .WithMessage("Route parameter 'backupId' is not a backup id.");
    }
}

/// <summary>Takes a backup of the stack: workspace, values without secrets, and the data under volumes/.</summary>
public class CreateStackBackup(IOperationLauncher launcher, IStackRepository stackRepository)
    : OperationEndpoint<StackRouteParams>
{
    public override void Configure()
    {
        Post("stacks/{projectName}/backups");
        Description(x => x.Accepts<StackRouteParams>());
        Summary(s =>
        {
            s.Summary = "Back up a stack.";
            s.Description = "Queues a backup. A running stack is stopped for the copy and started again. Secrets are not in the backup, only their names.";
            s.Response<OperationDTO>(202, "The backup was accepted. The Location header points at the operation.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "No managed stack exists for the provided project name.");
            s.Response(409, "Another operation is already running for this stack.");
        });
    }

    public override async Task HandleAsync(StackRouteParams req, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(req.ProjectName, ct);
        if (stack is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var operation = await launcher.LaunchAsync(
            OperationKind.BackupStack, stack.DockerProjectName, stack.StackName, new BackupStackCommand(stack.DockerProjectName), ct);
        await SendOperationAcceptedAsync(operation, ct);
    }
}

/// <summary>Lists the backups of a stack, newest first.</summary>
public class ListStackBackups(BackupStore store)
    : Endpoint<StackRouteParams, List<BackupManifest>>
{
    public override void Configure()
    {
        Get("stacks/{projectName}/backups");
        Summary(s =>
        {
            s.Summary = "List the backups of a stack.";
            s.Description = "Also lists backups of a stack that no longer exists.";
            s.Response<List<BackupManifest>>(200, "Backups, newest first.");
            s.Response(401, "The caller is not authenticated.");
        });
    }

    public override async Task HandleAsync(StackRouteParams req, CancellationToken ct)
        => await Send.OkAsync(await store.ListAsync(req.ProjectName, ct), ct);
}

/// <summary>Deletes one backup.</summary>
public class DeleteStackBackup(BackupStore store)
    : Endpoint<StackBackupRouteParams>
{
    public override void Configure()
    {
        Delete("stacks/{projectName}/backups/{backupId}");
        Description(x => x.Accepts<StackBackupRouteParams>());
        Summary(s =>
        {
            s.Summary = "Delete a backup.";
            s.Response(204, "The backup is deleted.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "There is no such backup.");
        });
    }

    public override async Task HandleAsync(StackBackupRouteParams req, CancellationToken ct)
    {
        if (await store.GetAsync(req.ProjectName, req.BackupId, ct) is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        store.Delete(req.ProjectName, req.BackupId);
        await Send.NoContentAsync(ct);
    }
}

public class RestoreStackBackupRequest : StackBackupRouteParams
{
    /// <summary><c>Full</c> puts workspace, values and data back; <c>DataOnly</c> only the data.</summary>
    public RestoreMode Mode { get; set; } = RestoreMode.Full;

    /// <summary>Confirms restoring data of another package version in <c>DataOnly</c> mode, at the caller's risk.</summary>
    public bool AcceptVersionMismatch { get; set; }
}

public class RestoreStackBackupRequestValidator : StackRouteValidator<RestoreStackBackupRequest>
{
    public RestoreStackBackupRequestValidator()
    {
        RuleFor(x => x.BackupId)
            .Must(id => { try { BackupStore.EnsureValidId(id); return true; } catch (ArgumentException) { return false; } })
            .WithMessage("Route parameter 'backupId' is not a backup id.");
    }
}

/// <summary>Restores a backup into its stack, with a safety backup taken first.</summary>
public class RestoreStackBackup(
    IOperationLauncher launcher,
    IStackRepository stackRepository,
    BackupStore store)
    : OperationEndpoint<RestoreStackBackupRequest>
{
    public override void Configure()
    {
        Post("stacks/{projectName}/backups/{backupId}/restore");
        Summary(s =>
        {
            s.Summary = "Restore a backup into its stack.";
            s.Description = "Takes a safety backup, stops the stack, empties its data folders and puts the backup back. If the stack does not come up, the safety backup is put back. Secrets stay as they are.";
            s.Response<OperationDTO>(202, "The restore was accepted. The Location header points at the operation.");
            s.Response(400, "The backup holds data of another version and acceptVersionMismatch was not set.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "The stack or the backup does not exist.");
            s.Response(409, "Another operation is already running for this stack.");
        });
    }

    public override async Task HandleAsync(RestoreStackBackupRequest req, CancellationToken ct)
    {
        var stack = await stackRepository.GetAsync(req.ProjectName, ct);
        var manifest = await store.GetAsync(req.ProjectName, req.BackupId, ct);
        if (stack is null || manifest is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        try
        {
            StackBackupWorkflow.EnsureVersionAccepted(stack, manifest, req.Mode, req.AcceptVersionMismatch);
        }
        catch (InvalidOperationException ex)
        {
            ThrowError(ex.Message, 400);
        }

        var operation = await launcher.LaunchAsync(
            OperationKind.RestoreStack, stack.DockerProjectName, stack.StackName,
            new RestoreStackBackupCommand(stack.DockerProjectName, req.BackupId, req.Mode, req.AcceptVersionMismatch), ct);
        await SendOperationAcceptedAsync(operation, ct);
    }
}
