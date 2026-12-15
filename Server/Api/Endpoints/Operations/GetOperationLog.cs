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
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Operations;

/// <summary>Which transcript, and how much of it.</summary>
public class GetOperationLogRequest
{
    [BindFrom("id")]
    public Guid Id { get; set; }

    /// <summary>
    /// Return only lines after this index. Default <c>-1</c> returns the whole transcript.
    /// A client that has been following the stream passes the last index it saw.
    /// </summary>
    [BindFrom("afterIndex")]
    public int AfterIndex { get; set; } = -1;
}

/// <summary>
/// Returns the output an operation has produced so far.
/// </summary>
public class GetOperationLog(IOperationRegistry registry, IOperationRecordRepository records)
    : Endpoint<GetOperationLogRequest, List<OperationLogLine>>
{
    public override void Configure()
    {
        Get("operations/{id}/log");
        Description(x => x.Accepts<GetOperationLogRequest>());
        Summary(s =>
        {
            s.Summary = "Get operation output.";
            s.Description = "Returns the lines an operation has written so far, oldest first. This is the same content the event stream pushes, so a client opening a stack after a deployment started still sees the whole transcript. Very long transcripts are trimmed from the front.";
            s.Response<List<OperationLogLine>>(200, "The captured lines.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(404, "This server has no record of that operation.");
        });
    }

    public override async Task HandleAsync(GetOperationLogRequest req, CancellationToken ct)
    {
        if (registry.Get(req.Id) is not null)
        {
            await Send.OkAsync(registry.GetLog(req.Id, req.AfterIndex).ToList(), ct);
            return;
        }

        // Swept from memory or from before a restart: the stored transcript, which is kept
        // for operations that did not succeed.
        if (await records.GetAsync(req.Id, ct) is { } record)
        {
            await Send.OkAsync(
                OperationRecordMapper.ReadLog(record).Where(l => l.Index > req.AfterIndex).ToList(), ct);
            return;
        }

        // Distinguish "no output yet" from "no such operation".
        await Send.NotFoundAsync(ct);
    }
}
