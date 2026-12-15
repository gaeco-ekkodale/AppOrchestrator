// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.Concurrent;

namespace Gaeco.AppOrchestrator.Abstractions.Environments;

/// <summary>A problem of an environment that is not tied to one operation.</summary>
/// <param name="Source">Who reported it, e.g. <c>mfe-sync</c>; one notice per source and environment.</param>
/// <param name="Message">What is wrong, as the failing call said it.</param>
/// <param name="Since">When it was first reported.</param>
public sealed record EnvironmentNotice(string Source, string Message, DateTimeOffset Since);

/// <summary>
/// Problems a module notices outside a single operation - a host it cannot reach, a token it
/// does not get - so they show at the environment instead of only in the log. In memory: a
/// restart starts clean, and the next attempt reports again.
/// </summary>
public interface IEnvironmentNotices
{
    /// <summary>Sets the notice of <paramref name="source"/>; <c>null</c> clears it.</summary>
    void Set(string environment, string source, string? message);

    IReadOnlyList<EnvironmentNotice> For(string environment);

    /// <summary>The environments that currently have a notice of <paramref name="source"/>.</summary>
    IReadOnlyList<string> EnvironmentsWith(string source);
}

/// <inheritdoc cref="IEnvironmentNotices"/>
public sealed class EnvironmentNotices : IEnvironmentNotices
{
    private readonly ConcurrentDictionary<(string Environment, string Source), EnvironmentNotice> _notices = new();

    public void Set(string environment, string source, string? message)
    {
        if (string.IsNullOrWhiteSpace(environment))
            return;

        if (message is null)
        {
            _notices.TryRemove((environment, source), out _);
            return;
        }

        _notices.AddOrUpdate(
            (environment, source),
            _ => new EnvironmentNotice(source, message, DateTimeOffset.UtcNow),
            (_, existing) => existing with { Message = message });
    }

    public IReadOnlyList<EnvironmentNotice> For(string environment)
        => _notices.Where(n => n.Key.Environment == environment)
            .Select(n => n.Value)
            .OrderBy(n => n.Since)
            .ToList();

    public IReadOnlyList<string> EnvironmentsWith(string source)
        => _notices.Keys.Where(k => k.Source == source).Select(k => k.Environment).Distinct().ToList();
}
