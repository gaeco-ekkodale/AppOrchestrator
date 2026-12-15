// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;

namespace Gaeco.AppOrchestrator.Domain.Models;

/// <summary>
/// Represents a user-created Docker network managed by the orchestrator.
/// Only networks explicitly created through the API are persisted here.
/// </summary>
public class Network
{
    /// <summary>
    /// Primary key – the Docker network name. Immutable after creation.
    /// </summary>
    [Key, Required, MaxLength(256)]
    public required string Name { get; set; }

    /// <summary>
    /// UTC timestamp when the network entry was created.
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// UTC timestamp of the last metadata update.
    /// </summary>
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Shared environment variables injected into every stack deployed on this network.
    /// </summary>
    public List<EnvironmentVariable> EnvironmentVariables { get; set; } = [];

    /// <summary>
    /// Version suffixes that are permitted as update targets for stacks on this network.
    /// When empty, all versions are considered. When set, only versions whose string
    /// contains <c>-{suffix}</c> are shown as available updates.
    /// Example: ["test", "staging"] allows "1.0.0-test" and "1.0.0-staging".
    /// </summary>
    public List<AllowedVersionSuffix> AllowedVersionSuffixes { get; set; } = [];

    /// <summary>
    /// Bumped whenever the effective set of shared variables actually changes.
    ///
    /// A counter rather than a timestamp, and compared against
    /// <see cref="Stack.DeployedNetworkVariablesVersion"/> to tell which stacks are running
    /// with variables that have since moved on. Timestamps were the obvious alternative and
    /// the wrong one: <see cref="UpdatedAt"/> moves for every edit including ones that touch
    /// no variable at all, so every stack would look out of date after a version-policy
    /// change. An integer also has no clock skew and no trouble with two edits in the same
    /// millisecond.
    /// </summary>
    public int VariablesVersion { get; set; } = 1;

    /// <summary>Whether packages marked as pre-release may be installed.</summary>
    public bool AllowPreReleases { get; set; } = true;

    /// <summary>Refuse packages whose compose file uses an image without a fixed tag (none, <c>latest*</c>, a variable).</summary>
    public bool RequireFixedImageTags { get; set; }

    /// <summary>Whether a stack may be updated to an older version.</summary>
    public bool AllowDowngrade { get; set; } = true;

    /// <summary>How often the whole environment is backed up on its own.</summary>
    public BackupInterval BackupInterval { get; set; } = BackupInterval.None;

    /// <summary>Time of day (UTC) a scheduled backup runs.</summary>
    public TimeOnly BackupTimeUtc { get; set; } = new(2, 0);

    /// <summary>
    /// When the last scheduled backup was started. A run counts as done even if it failed;
    /// the next one comes on schedule instead of being retried.
    /// </summary>
    public DateTime? LastScheduledBackupAt { get; set; }

    /// <summary>
    /// Stacks that are assigned to this network.
    /// </summary>
    public virtual ICollection<Stack> Stacks { get; set; } = [];
}

/// <summary>
/// Represents an environment variable key-value pair associated with a Network
/// for shared configuration across stacks connected to the same network.
/// Configured as an EF Core owned type on <see cref="Network"/>.
/// </summary>
public class EnvironmentVariable
{
    /// <summary>
    /// Variable name (e.g. <c>DATABASE_HOST</c>).
    /// </summary>
    [Required, MaxLength(100)]
    public required string Name { get; set; }

    /// <summary>
    /// Variable value; protected (encrypted) when <see cref="IsSecret"/> is set.
    /// </summary>
    [Required, MaxLength(4000)]
    public required string Value { get; set; }

    /// <summary>
    /// A secret is stored encrypted and never returned by the API, only whether it is set.
    /// </summary>
    public bool IsSecret { get; set; }
}

/// <summary>
/// A single version-suffix entry on a <see cref="Network"/> that controls
/// which package versions are eligible as update notifications for stacks on this network.
/// Configured as an EF Core owned type on <see cref="Network"/>.
/// </summary>
public class AllowedVersionSuffix
{
    /// <summary>
    /// The channel (e.g. <c>dev</c>, <c>rc</c>, <c>staging</c>, <c>customer-acme</c>), or empty
    /// for final versions. A version is eligible when its pre-release part starts with the
    /// channel as whole identifiers: <c>dev</c> matches <c>0.9.5-dev.3</c>.
    /// </summary>
    [Required, MaxLength(100)]
    public required string Suffix { get; set; }
}

/// <summary>How often an environment is backed up on its own.</summary>
public enum BackupInterval
{
    None,
    Daily,
    Weekly
}
