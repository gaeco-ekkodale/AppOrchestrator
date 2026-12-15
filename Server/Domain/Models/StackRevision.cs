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
/// The values a stack runs with, as of one change.
///
/// The newest revision of a stack is the one in effect. Compose file, package files and data
/// stay in the workspace; only the values live here, so secrets can be protected and nothing
/// has to be parsed back out of a text file.
/// </summary>
public class StackRevision
{
    [Key]
    public long Id { get; set; }

    public Guid StackId { get; set; }

    /// <summary>Counts up per stack, starting at 1.</summary>
    public int Number { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(256)]
    public string? CreatedBy { get; set; }

    public StackRevisionReason Reason { get; set; }

    /// <summary>Package version in effect with this revision; empty for custom stacks.</summary>
    [MaxLength(50)]
    public string? PackageVersion { get; set; }

    /// <summary>SHA-256 of the compose file this revision was applied with.</summary>
    [MaxLength(64)]
    public string? ComposeChecksum { get; set; }

    /// <summary>
    /// Stack-specific values that are not secret, handed to <c>docker compose</c> as process
    /// environment.
    /// </summary>
    public Dictionary<string, string> Values { get; set; } = [];

    /// <summary>
    /// Secret values by name, protected (encrypted). A field is secret when the package's env
    /// schema gives it the type <c>password</c>.
    /// </summary>
    public Dictionary<string, string> Secrets { get; set; } = [];
}

/// <summary>What caused a revision.</summary>
public enum StackRevisionReason
{
    Installed,
    Updated,
    ValuesChanged,
    ComposeChanged,
    Cloned,
    /// <summary>Taken over from a workspace <c>.env</c> file.</summary>
    Adopted,
    SharedVariablesRemoved,
    Restored
}
