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

namespace Gaeco.AppOrchestrator.Api.Shared.DTOs;

/// <summary>
/// API response model for a user-created Docker network.
/// </summary>
public class NetworkDTO
{
    /// <summary>
    /// Docker network name – the immutable primary key.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// UTC timestamp when the network was created.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// UTC timestamp of the last metadata update.
    /// </summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>
    /// Shared environment variables injected into every stack on this network.
    /// </summary>
    public List<EnvironmentVariableDTO> EnvironmentVariables { get; set; } = [];

    /// <summary>
    /// Version suffixes that restrict update notifications for stacks on this network.
    /// Empty means no restriction. Example: ["test", "staging"].
    /// </summary>
    public List<string> AllowedVersionSuffixes { get; set; } = [];

    /// <summary>Whether packages marked as pre-release may be installed.</summary>
    public bool AllowPreReleases { get; set; } = true;

    /// <summary>Refuse packages whose images have no fixed tag.</summary>
    public bool RequireFixedImageTags { get; set; }

    /// <summary>Whether a stack may be updated to an older version.</summary>
    public bool AllowDowngrade { get; set; } = true;

    /// <summary>How often the environment is backed up on its own.</summary>
    public BackupInterval BackupInterval { get; set; }

    /// <summary>Time of day (UTC) of a scheduled backup.</summary>
    public TimeOnly BackupTimeUtc { get; set; }

    /// <summary>
    /// Problems of the environment outside a single operation, e.g. a plugin host that could
    /// not be synced or a token the orchestrator did not get for it.
    /// </summary>
    public List<EnvironmentNoticeDTO> Notices { get; set; } = [];

    /// <summary>
    /// Stacks currently assigned to this network (lightweight summary).
    /// </summary>
    public List<NetworkStackSummary> Stacks { get; set; } = [];
}

/// <summary>
/// Key-value pair representing a shared network environment variable.
/// </summary>
public class EnvironmentVariableDTO
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The value; always empty for a secret.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>A secret is stored encrypted and never returned.</summary>
    public bool IsSecret { get; set; }
}

/// <summary>
/// Lightweight stack summary embedded inside <see cref="NetworkDTO"/>.
/// </summary>
public class NetworkStackSummary
{
    /// <summary>
    /// User-defined stack name.
    /// </summary>
    public string StackName { get; set; } = string.Empty;

    /// <summary>
    /// Docker Compose project name.
    /// </summary>
    public string DockerProjectName { get; set; } = string.Empty;
}

/// <summary>One stack that runs with the environment's shared variables.</summary>
public class AffectedStackDTO
{
    public string StackName { get; set; } = string.Empty;

    public string DockerProjectName { get; set; } = string.Empty;

    /// <summary>Live state, so the client can tell a stopped stack from a running one.</summary>
    public StackStatus Status { get; set; }

    /// <summary>
    /// Whether this stack is running with variables that have since changed.
    ///
    /// Unknown counts as drifted: a stack deployed before this was tracked has no recorded
    /// version, and claiming it is up to date would be a guess in the direction that hides
    /// the problem.
    /// </summary>
    public bool IsDrifted { get; set; }

    public DateTime? LastDeployedAt { get; set; }
}

/// <summary>
/// What changed, and what now runs with something out of date.
/// </summary>
public class UpdateNetworkResponse
{
    public NetworkDTO Network { get; set; } = new();

    /// <summary>
    /// Whether the effective set of shared variables actually changed.
    ///
    /// Worth more than it looks: without it the client would offer a redeploy after a pure
    /// version-policy change, and a prompt that cries wolf is one people learn to dismiss
    /// without reading.
    /// </summary>
    public bool VariablesChanged { get; set; }

    /// <summary>The environment's stacks, with whether each is now out of date.</summary>
    public IReadOnlyList<AffectedStackDTO> AffectedStacks { get; set; } = [];
}

/// <summary>A problem of an environment, reported by the part of the orchestrator that ran into it.</summary>
public class EnvironmentNoticeDTO
{
    /// <summary>Who reported it, e.g. <c>mfe-sync</c> or <c>platform-key</c>.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>What went wrong, as the failing call said it.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Since when.</summary>
    public DateTimeOffset Since { get; set; }
}
