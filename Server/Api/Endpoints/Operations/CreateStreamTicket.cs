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
using FastEndpoints;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Operations;

/// <summary>A one-time ticket for opening the operation event stream.</summary>
public class StreamTicketDTO
{
    /// <summary>Pass this as the <c>ticket</c> query parameter of the stream endpoint.</summary>
    public string Ticket { get; set; } = string.Empty;

    /// <summary>When the ticket stops being accepted.</summary>
    public DateTime ExpiresAt { get; set; }
}

/// <summary>
/// Issues a one-time ticket for the operation event stream.
/// </summary>
public class CreateStreamTicket(IStreamTicketStore ticketStore)
    : EndpointWithoutRequest<StreamTicketDTO>
{
    public override void Configure()
    {
        Post("operations/stream-ticket");
        Summary(s =>
        {
            s.Summary = "Create an event stream ticket.";
            s.Description = "Issues a single-use ticket, valid for one minute, that authorises one connection to the operation event stream. Needed because the browser's EventSource cannot send an Authorization header.";
            s.Response<StreamTicketDTO>(200, "The ticket.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "Too many outstanding tickets.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var userName = User.Identity?.Name ?? "unknown";
        var (ticket, expiresAt) = ticketStore.Issue(userName);

        await Send.OkAsync(new StreamTicketDTO { Ticket = ticket, ExpiresAt = expiresAt }, ct);
    }
}
