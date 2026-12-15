// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services.Docker;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.SystemStatus;

/// <summary>A problem of the orchestrator's host.</summary>
public class SystemWarningDTO
{
    public string Key { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;
}

/// <summary>Lists problems of the host the orchestrator runs on, e.g. a Docker Engine that is too old.</summary>
public class GetSystemWarnings(ISystemWarnings warnings) : EndpointWithoutRequest<List<SystemWarningDTO>>
{
    public override void Configure()
    {
        Get("system/warnings");
        Summary(s =>
        {
            s.Summary = "List system warnings.";
            s.Description = "Problems of the host the orchestrator runs on that every operator should see, e.g. a Docker Engine older than the supported minimum.";
            s.Response<List<SystemWarningDTO>>(200, "The current warnings; empty when there are none.");
            s.Response(401, "The caller is not authenticated.");
        });
    }

    public override Task HandleAsync(CancellationToken ct)
        => Send.OkAsync(warnings.All().Select(w => new SystemWarningDTO { Key = w.Key, Message = w.Message }).ToList(), ct);
}
