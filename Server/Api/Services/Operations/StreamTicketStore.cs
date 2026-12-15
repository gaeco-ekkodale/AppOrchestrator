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
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <inheritdoc cref="IStreamTicketStore"/>
public sealed class StreamTicketStore : IStreamTicketStore
{
    /// <summary>
    /// Long enough for the browser to follow up with the stream request, short enough that a
    /// leaked URL is worthless by the time anyone reads it.
    /// </summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>Bound on outstanding tickets, so issuing cannot be used to exhaust memory.</summary>
    private const int MaxOutstanding = 1000;

    private readonly ConcurrentDictionary<string, Ticket> _tickets = new(StringComparer.Ordinal);

    public (string Ticket, DateTime ExpiresAt) Issue(string userName)
    {
        PruneExpired();

        if (_tickets.Count >= MaxOutstanding)
            throw new InvalidOperationException("Too many outstanding stream tickets. Try again shortly.");

        var value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var expiresAt = DateTime.UtcNow.Add(Lifetime);
        _tickets[value] = new Ticket(userName, expiresAt);

        return (value, expiresAt);
    }

    public bool TryRedeem(string? ticket, out string userName)
    {
        userName = string.Empty;

        if (string.IsNullOrWhiteSpace(ticket))
            return false;

        // Removing is the redemption: a ticket that was already used is simply gone.
        if (!_tickets.TryRemove(ticket, out var entry))
            return false;

        if (entry.ExpiresAt <= DateTime.UtcNow)
            return false;

        userName = entry.UserName;
        return true;
    }

    private void PruneExpired()
    {
        var now = DateTime.UtcNow;

        foreach (var (value, entry) in _tickets)
        {
            if (entry.ExpiresAt <= now)
                _tickets.TryRemove(value, out _);
        }
    }

    private record Ticket(string UserName, DateTime ExpiresAt);
}
