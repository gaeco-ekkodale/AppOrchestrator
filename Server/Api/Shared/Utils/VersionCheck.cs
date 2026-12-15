// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

public static class VersionCheck
{
    /// <summary>
    /// The reason the version is refused, or <c>null</c> if the network allows it.
    ///
    /// Returned rather than thrown so the caller decides the status code, and written here
    /// rather than in each endpoint so the wording of the refusal exists once.
    /// </summary>
    public static string? DescribeViolation(Network? network, string version, string networkName)
    {
        if (network is null || network.AllowedVersionSuffixes.Count == 0)
            return null;

        if (IsVersionAllowed(version, network.AllowedVersionSuffixes))
            return null;

        var channels = string.Join(
            ", ",
            network.AllowedVersionSuffixes
                .Select(s => NormalizeChannel(s.Suffix))
                .Select(c => c == "" ? "(stable)" : $"-{c}"));

        return $"Version '{version}' is not allowed for environment '{networkName}'. " +
               $"Allowed channels: {channels}.";
    }

    public static bool IsVersionAllowed(string version, List<AllowedVersionSuffix> allowedSuffixes)
    {
        if (allowedSuffixes.Count == 0) return true;
        var preRelease = VersionRules.PreRelease(version);
        return allowedSuffixes.Any(s => IsOnChannel(preRelease, s.Suffix));
    }

    /// <summary>
    /// Whether a pre-release part (<c>null</c> for a final version) belongs to a channel. The
    /// channel is the pre-release's leading identifier: <c>dev.3</c> is on <c>dev</c>,
    /// <c>staging</c> on <c>staging</c>; the empty channel stands for final versions. A channel
    /// may be written with a leading <c>-</c> and may itself span identifiers (<c>rc.1</c>).
    /// </summary>
    public static bool IsOnChannel(string? preRelease, string channel)
    {
        channel = NormalizeChannel(channel);
        if (channel == "") return preRelease is null;
        return preRelease is not null &&
               (preRelease.Equals(channel, StringComparison.OrdinalIgnoreCase) ||
                preRelease.StartsWith(channel + ".", StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeChannel(string channel) => channel.Trim().TrimStart('-');
}
