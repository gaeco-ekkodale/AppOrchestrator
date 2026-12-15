// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.Routing;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Backups;
using Gaeco.AppOrchestrator.Api.Services.Operations.Handlers;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Networks.Backups;

public class EnvironmentRouteParams
{
    [BindFrom("name")]
    public string Name { get; set; } = string.Empty;
}

public class EnvironmentSetRouteParams : EnvironmentRouteParams
{
    [BindFrom("setId")]
    public string SetId { get; set; } = string.Empty;
}

internal static class EnvironmentRouteRules
{
    public static bool IsNetwork(string name) => Valid(() => BackupStore.EnsureValidNetwork(name));
    public static bool IsId(string id) => Valid(() => BackupStore.EnsureValidId(id));

    private static bool Valid(Action check)
    {
        try { check(); return true; }
        catch (ArgumentException) { return false; }
    }
}

/// <summary>Backs up every stack of the environment at the same moment.</summary>
public class CreateEnvironmentBackup(
    IOperationLauncher launcher,
    INetworkRepository networkRepository,
    IEnvironmentBackups environmentBackups)
    : OperationEndpoint<EnvironmentRouteParams>
{
    public override void Configure()
    {
        Post("networks/{name}/backups");
        Description(x => x.Accepts<EnvironmentRouteParams>());
        Summary(s =>
        {
            s.Summary = "Back up an environment.";
            s.Description = "Stops every stack of the environment, backs each one up, and starts the ones that were running. The set also keeps the environment's shared variables (secrets only by name) and version rules, so it can be created anew.";
            s.Response<OperationDTO>(202, "The backup was accepted.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "The environment does not exist.");
            s.Response(409, "An operation is running on a stack of the environment.");
        });
    }

    public override async Task HandleAsync(EnvironmentRouteParams req, CancellationToken ct)
    {
        if (!EnvironmentRouteRules.IsNetwork(req.Name) || await networkRepository.GetByNameAsync(req.Name, ct) is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var operation = await launcher.LaunchAsync(
            OperationKind.BackupEnvironment, EnvironmentOperation.Key(req.Name), null,
            new BackupEnvironmentCommand(req.Name, BackupReason.Manual), ct,
            await environmentBackups.StacksOfAsync(req.Name, ct));
        await SendOperationAcceptedAsync(operation, ct);
    }
}

/// <summary>Lists the environment backups, newest first.</summary>
public class ListEnvironmentBackups(BackupStore store)
    : Endpoint<EnvironmentRouteParams, List<BackupSetManifest>>
{
    public override void Configure()
    {
        Get("networks/{name}/backups");
        Summary(s =>
        {
            s.Summary = "List the backups of an environment.";
            s.Response<List<BackupSetManifest>>(200, "Environment backups, newest first.");
            s.Response(401, "The caller is not authenticated.");
        });
    }

    public override async Task HandleAsync(EnvironmentRouteParams req, CancellationToken ct)
        => await Send.OkAsync(EnvironmentRouteRules.IsNetwork(req.Name) ? await store.ListSetsAsync(req.Name, ct) : [], ct);
}

/// <summary>Deletes an environment backup with the backups of its stacks.</summary>
public class DeleteEnvironmentBackup(BackupStore store)
    : Endpoint<EnvironmentSetRouteParams>
{
    public override void Configure()
    {
        Delete("networks/{name}/backups/{setId}");
        Description(x => x.Accepts<EnvironmentSetRouteParams>());
        Summary(s =>
        {
            s.Summary = "Delete an environment backup.";
            s.Response(204, "Deleted, with the backups of its stacks.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "There is no such environment backup.");
        });
    }

    public override async Task HandleAsync(EnvironmentSetRouteParams req, CancellationToken ct)
    {
        var set = EnvironmentRouteRules.IsNetwork(req.Name) && EnvironmentRouteRules.IsId(req.SetId)
            ? await store.GetSetAsync(req.Name, req.SetId, ct)
            : null;
        if (set is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        store.DeleteSet(set);
        await Send.NoContentAsync(ct);
    }
}

public class RestoreEnvironmentBackupRequest : EnvironmentSetRouteParams
{
    /// <summary>Environment to restore into. Defaults to the one the backup was taken of; created if it does not exist.</summary>
    public string? TargetNetwork { get; set; }

    /// <summary>Secrets per stack name. Stacks restored in place keep theirs unless given; new stacks need their required ones.</summary>
    public Dictionary<string, Dictionary<string, string>> StackSecrets { get; set; } = [];

    /// <summary>Values of the environment's secret variables, which the backup does not contain.</summary>
    public Dictionary<string, string> SharedSecrets { get; set; } = [];
}

/// <summary>
/// Restores every stack of an environment backup as one transaction: if one step fails,
/// everything is put back as it was.
/// </summary>
public class RestoreEnvironmentBackup(
    IOperationLauncher launcher,
    BackupStore store,
    IEnvironmentBackups environmentBackups)
    : OperationEndpoint<RestoreEnvironmentBackupRequest>
{
    public override void Configure()
    {
        Post("networks/{name}/backups/{setId}/restore");
        Summary(s =>
        {
            s.Summary = "Restore an environment backup.";
            s.Description = "Restores every stack of the set into the target environment: existing ones in place after a safety backup, missing ones as new stacks. The environment's variables come from the set; secrets from the request. If one step fails, new stacks are removed, existing ones restored from their safety backups, the variables reset, and an environment created for the restore deleted.";
            s.Response<OperationDTO>(202, "The restore was accepted.");
            s.Response(400, "The restore cannot go ahead; the message says why.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "There is no such environment backup.");
            s.Response(409, "An operation is running on a stack the restore touches.");
        });
    }

    public override async Task HandleAsync(RestoreEnvironmentBackupRequest req, CancellationToken ct)
    {
        var target = string.IsNullOrWhiteSpace(req.TargetNetwork) ? req.Name : req.TargetNetwork;
        var set = EnvironmentRouteRules.IsNetwork(req.Name) && EnvironmentRouteRules.IsId(req.SetId)
            ? await store.GetSetAsync(req.Name, req.SetId, ct)
            : null;
        if (set is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (!EnvironmentRouteRules.IsNetwork(target))
            ThrowError($"'{target}' is not a valid environment name.", 400);

        var request = new EnvironmentRestoreRequest(target, req.StackSecrets, req.SharedSecrets);
        try
        {
            await environmentBackups.CheckRestoreAsync(set, request, ct);
        }
        catch (RestoreRefusedException ex)
        {
            ThrowError(ex.Message, ex.StatusCode);
        }

        var operation = await launcher.LaunchAsync(
            OperationKind.RestoreEnvironment, EnvironmentOperation.Key(target), null,
            new RestoreEnvironmentCommand(req.Name, req.SetId, request), ct,
            await environmentBackups.ProjectsTouchedByRestoreAsync(set, target, ct));
        await SendOperationAcceptedAsync(operation, ct);
    }
}

public class ExportEnvironmentBackupRequest : EnvironmentSetRouteParams
{
    /// <summary>Encrypts the export with this password. Leave empty for a plain ZIP.</summary>
    public string? Password { get; set; }
}

/// <summary>Writes an environment backup as one file; download it once the operation is done.</summary>
public class ExportEnvironmentBackup(IOperationLauncher launcher, BackupStore store)
    : OperationEndpoint<ExportEnvironmentBackupRequest>
{
    public override void Configure()
    {
        Post("networks/{name}/backups/{setId}/export");
        Summary(s =>
        {
            s.Summary = "Export an environment backup.";
            s.Response<OperationDTO>(202, "The export was accepted.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "There is no such environment backup.");
        });
    }

    public override async Task HandleAsync(ExportEnvironmentBackupRequest req, CancellationToken ct)
    {
        if (!EnvironmentRouteRules.IsNetwork(req.Name) || !EnvironmentRouteRules.IsId(req.SetId) ||
            await store.GetSetAsync(req.Name, req.SetId, ct) is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (!string.IsNullOrEmpty(req.Password) && req.Password.Length < 8)
            ThrowError("The password needs at least 8 characters.", 400);

        var operation = await launcher.LaunchAsync(
            OperationKind.ExportBackup, EnvironmentOperation.Key(req.Name), null,
            new ExportEnvironmentBackupCommand(req.Name, req.SetId, string.IsNullOrEmpty(req.Password) ? null : req.Password), ct);
        await SendOperationAcceptedAsync(operation, ct);
    }
}

/// <summary>Downloads the export of an environment backup.</summary>
public class DownloadEnvironmentBackupExport(BackupTransfer transfer)
    : Endpoint<EnvironmentSetRouteParams>
{
    public override void Configure()
    {
        Get("networks/{name}/backups/{setId}/export");
        Description(x => x.Accepts<EnvironmentSetRouteParams>().Produces(200, contentType: "application/octet-stream"));
        Summary(s =>
        {
            s.Summary = "Download an environment backup export.";
            s.Response(200, "The export file.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "The backup was not exported, or the export has expired.");
        });
    }

    public override async Task HandleAsync(EnvironmentSetRouteParams req, CancellationToken ct)
    {
        var path = EnvironmentRouteRules.IsNetwork(req.Name) && EnvironmentRouteRules.IsId(req.SetId)
            ? transfer.FindExport(EnvironmentBackupExports.OwnerKey(req.Name), req.SetId)
            : null;
        if (path is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.FileAsync(new FileInfo(path), $"{req.Name}-{Path.GetFileName(path)}", cancellation: ct);
    }
}

public class UpdateBackupScheduleRequest : EnvironmentRouteParams
{
    public BackupInterval Interval { get; set; }

    /// <summary>Time of day (UTC), e.g. <c>02:00</c>.</summary>
    public TimeOnly TimeUtc { get; set; } = new(2, 0);
}

/// <summary>Sets how often the environment is backed up on its own.</summary>
public class UpdateBackupSchedule(INetworkRepository networkRepository)
    : Endpoint<UpdateBackupScheduleRequest>
{
    public override void Configure()
    {
        Put("networks/{name}/backup-schedule");
        Summary(s =>
        {
            s.Summary = "Set the backup schedule of an environment.";
            s.Description = "None, Daily or Weekly at the given time of day (UTC). A scheduled run backs up the whole environment; one that fails is not retried, the next comes on schedule.";
            s.Response(204, "The schedule is set.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "The environment does not exist.");
        });
    }

    public override async Task HandleAsync(UpdateBackupScheduleRequest req, CancellationToken ct)
    {
        var network = await networkRepository.GetByNameAsync(req.Name, ct);
        if (network is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        network.BackupInterval = req.Interval;
        network.BackupTimeUtc = req.TimeUtc;
        network.UpdatedAt = DateTime.UtcNow;
        await networkRepository.UpdateAsync(network, ct);
        await Send.NoContentAsync(ct);
    }
}
