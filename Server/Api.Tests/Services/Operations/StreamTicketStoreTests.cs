// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services.Operations;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Operations;

public class StreamTicketStoreTests
{
    private readonly StreamTicketStore _store = new();

    [Fact]
    public void AnIssuedTicket_IsAcceptedOnce()
    {
        var (ticket, expiresAt) = _store.Issue("alice");

        Assert.True(_store.TryRedeem(ticket, out var userName));
        Assert.Equal("alice", userName);
        Assert.True(expiresAt > DateTime.UtcNow);
    }

    [Fact]
    public void AReplayedTicket_IsRefused()
    {
        // The ticket travels in a URL, so it will end up in access logs and browser history.
        // Single use is what keeps that harmless.
        var (ticket, _) = _store.Issue("alice");
        _store.TryRedeem(ticket, out _);

        Assert.False(_store.TryRedeem(ticket, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-ticket")]
    public void AnUnknownTicket_IsRefused(string? ticket)
        => Assert.False(_store.TryRedeem(ticket, out _));

    [Fact]
    public void EachTicket_IsDistinct()
    {
        var (first, _) = _store.Issue("alice");
        var (second, _) = _store.Issue("alice");

        Assert.NotEqual(first, second);
    }
}
