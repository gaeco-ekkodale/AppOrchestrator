// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <summary>Checks a package version against the rules of an environment, fetching what the rules need.</summary>
public interface IVersionRulesCheck
{
    /// <returns>The first rule the version breaks, or <c>null</c>.</returns>
    Task<string?> FindViolationAsync(
        Network network, AppRegistry registry, string packageId, string version, string? currentVersion,
        CancellationToken ct = default);
}

/// <inheritdoc cref="IVersionRulesCheck"/>
public class VersionRulesCheck(IAppRegistryClient registryClient) : IVersionRulesCheck
{
    public async Task<string?> FindViolationAsync(
        Network network, AppRegistry registry, string packageId, string version, string? currentVersion,
        CancellationToken ct = default)
    {
        // Only fetched when a rule needs it: most environments set none of them.
        var isPreRelease = network.AllowPreReleases
            ? (bool?)null
            : await registryClient.FetchIsPreReleaseAsync(registry, packageId, version, ct);

        string? compose = null;
        if (network.RequireFixedImageTags)
        {
            await using var stream = await registryClient.FetchComposeFileAsync(registry, packageId, version, ct);
            using var reader = new StreamReader(stream);
            compose = await reader.ReadToEndAsync(ct);
        }

        return VersionRules.Violation(network, version, isPreRelease, compose, currentVersion);
    }
}
