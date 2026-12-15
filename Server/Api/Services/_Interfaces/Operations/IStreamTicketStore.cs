// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

/// <summary>
/// Short-lived one-time tickets that let the browser open the event stream.
///
/// The browser's <c>EventSource</c> cannot set an Authorization header, so the token has to
/// travel some other way. A ticket in the query string is preferable to the JWT itself: it is
/// valid once, for a minute, and only for streaming — an access log or a referrer leaking it
/// gives an attacker nothing useful.
/// </summary>
public interface IStreamTicketStore
{
    /// <summary>Issues a ticket for the authenticated user.</summary>
    /// <param name="userName">Who the ticket belongs to; carried into the stream's log lines.</param>
    /// <returns>The ticket value and when it stops being valid.</returns>
    (string Ticket, DateTime ExpiresAt) Issue(string userName);

    /// <summary>
    /// Consumes a ticket. A ticket works exactly once, so a replayed URL is refused.
    /// </summary>
    /// <returns><c>true</c> and the owner when the ticket was valid and unused.</returns>
    bool TryRedeem(string? ticket, out string userName);
}
