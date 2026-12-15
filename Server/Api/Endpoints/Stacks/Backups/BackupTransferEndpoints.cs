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
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using FastEndpoints;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Stacks.Backups;

public class RestoreStackBackupAsNewRequest : StackBackupRouteParams
{
    /// <summary>Name of the new stack.</summary>
    public string StackName { get; set; } = string.Empty;

    /// <summary>Environment of the new stack. Its shared variables apply.</summary>
    public string NetworkName { get; set; } = string.Empty;

    /// <summary>The secrets, which a backup does not contain. Required ones must be given.</summary>
    public Dictionary<string, string> Secrets { get; set; } = [];
}

public class RestoreStackBackupAsNewRequestValidator : StackRouteValidator<RestoreStackBackupAsNewRequest>
{
    public RestoreStackBackupAsNewRequestValidator()
    {
        RuleFor(x => x.StackName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NetworkName).NotEmpty().MaximumLength(100);
    }
}

/// <summary>
/// Creates a new stack from a backup: under another name, in another environment, or from an
/// imported backup of another instance.
/// </summary>
public class RestoreStackBackupAsNew(
    IOperationLauncher launcher,
    BackupStore store,
    IRestoreAsNew restoreAsNew)
    : OperationEndpoint<RestoreStackBackupAsNewRequest>
{
    public override void Configure()
    {
        Post("stacks/{projectName}/backups/{backupId}/restore-as");
        Summary(s =>
        {
            s.Summary = "Restore a backup as a new stack.";
            s.Description = "Workspace, values and data come from the backup, secrets from the request. Before anything changes: the environment must exist, the name be free, the backup's registry be registered here, its version allowed by the environment, and every required value set.";
            s.Response<OperationDTO>(202, "The restore was accepted. The Location header points at the operation.");
            s.Response(400, "The restore cannot go ahead; the message says why.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "There is no such backup.");
            s.Response(409, "A stack with that name already exists in the environment.");
        });
    }

    public override async Task HandleAsync(RestoreStackBackupAsNewRequest req, CancellationToken ct)
    {
        var manifest = await store.GetAsync(req.ProjectName, req.BackupId, ct);
        if (manifest is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        try
        {
            await restoreAsNew.CheckAsync(manifest, req.StackName, req.NetworkName, req.Secrets, ct);
        }
        catch (RestoreRefusedException ex)
        {
            ThrowError(ex.Message, ex.StatusCode);
        }

        var newProject = ProjectName.FromStackName(req.StackName, req.NetworkName);
        var operation = await launcher.LaunchAsync(
            OperationKind.RestoreStackAsNew, newProject, req.StackName,
            new RestoreStackAsNewCommand(req.ProjectName, req.BackupId, req.StackName, req.NetworkName, req.Secrets), ct);
        await SendOperationAcceptedAsync(operation, ct);
    }
}

public class ExportStackBackupRequest : StackBackupRouteParams
{
    /// <summary>Encrypts the export with this password. Leave empty for a plain ZIP.</summary>
    public string? Password { get; set; }
}

public class ExportStackBackupRequestValidator : StackRouteValidator<ExportStackBackupRequest>
{
    public ExportStackBackupRequestValidator()
    {
        RuleFor(x => x.Password).MinimumLength(8).When(x => !string.IsNullOrEmpty(x.Password));
    }
}

/// <summary>Writes a backup as one file for another instance; download it when the operation is done.</summary>
public class ExportStackBackup(IOperationLauncher launcher, BackupStore store)
    : OperationEndpoint<ExportStackBackupRequest>
{
    public override void Configure()
    {
        Post("stacks/{projectName}/backups/{backupId}/export");
        Summary(s =>
        {
            s.Summary = "Export a backup.";
            s.Description = "Queues writing the backup as one file (ZIP, or encrypted with the given password). Download it with GET on the same path once the operation has finished. Exports are deleted after a day.";
            s.Response<OperationDTO>(202, "The export was accepted.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "There is no such backup.");
        });
    }

    public override async Task HandleAsync(ExportStackBackupRequest req, CancellationToken ct)
    {
        if (await store.GetAsync(req.ProjectName, req.BackupId, ct) is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var password = string.IsNullOrEmpty(req.Password) ? null : req.Password;
        var operation = await launcher.LaunchAsync(
            OperationKind.ExportBackup, req.ProjectName, null,
            new ExportStackBackupCommand(req.ProjectName, req.BackupId, password), ct);
        await SendOperationAcceptedAsync(operation, ct);
    }
}

/// <summary>Downloads the export of a backup.</summary>
public class DownloadStackBackupExport(BackupTransfer transfer)
    : Endpoint<StackBackupRouteParams>
{
    public override void Configure()
    {
        Get("stacks/{projectName}/backups/{backupId}/export");
        Description(x => x.Accepts<StackBackupRouteParams>().Produces(200, contentType: "application/octet-stream"));
        Summary(s =>
        {
            s.Summary = "Download a backup export.";
            s.Response(200, "The export file.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "The backup was not exported, or the export has expired.");
        });
    }

    public override async Task HandleAsync(StackBackupRouteParams req, CancellationToken ct)
    {
        var path = transfer.FindExport(req.ProjectName, req.BackupId);
        if (path is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.FileAsync(new FileInfo(path), $"{req.ProjectName}-{Path.GetFileName(path)}", cancellation: ct);
    }
}

/// <summary>
/// Takes an exported backup into this instance. The file is the request body; the password of
/// an encrypted export goes in the header <c>X-Backup-Password</c>, never in the URL.
/// </summary>
public class ImportBackup(BackupTransfer transfer)
    : EndpointWithoutRequest<ImportedBackup>
{
    public override void Configure()
    {
        Post("backups/import");
        Options(x => x.WithMetadata(new DisableRequestSizeLimitAttribute()));
        Summary(s =>
        {
            s.Summary = "Import a backup export.";
            s.Description = "Send the export file as the raw request body. Every path is checked and every backup verified before anything is stored. Afterwards restore it with restore-as.";
            s.Response<ImportedBackup>(200, "What was imported.");
            s.Response(400, "The file is not a valid export, or the password is wrong.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "A backup in the export already exists here.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var password = HttpContext.Request.Headers["X-Backup-Password"].FirstOrDefault();

        try
        {
            await Send.OkAsync(await transfer.ImportAsync(HttpContext.Request.Body, password, ct), ct);
        }
        catch (InvalidDataException ex)
        {
            ThrowError(ex.Message, 400);
        }
        catch (InvalidOperationException ex)
        {
            ThrowError(ex.Message, 409);
        }
    }
}
