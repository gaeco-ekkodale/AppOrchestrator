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
/// Several stacks applied together from a blueprint. A stack belongs to at most one project,
/// so two blueprints cannot overwrite each other's stacks.
/// </summary>
public class Project
{
    [Key, MaxLength(100)]
    public required string Name { get; set; }

    [Required, MaxLength(256)]
    public required string NetworkName { get; set; }

    /// <summary>The blueprint last applied successfully, as YAML.</summary>
    public string? Blueprint { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One application of a blueprint to a project.</summary>
public class BlueprintRun
{
    [Key]
    public Guid Id { get; set; }

    [Required, MaxLength(100)]
    public required string ProjectName { get; set; }

    /// <summary>The operation that carries the run; its state tells whether it was interrupted.</summary>
    public Guid OperationId { get; set; }

    /// <summary><c>Running</c>, <c>Succeeded</c>, <c>RolledBack</c> or <c>RollbackFailed</c>.</summary>
    [Required, MaxLength(30)]
    public required string Status { get; set; }

    /// <summary>The blueprint of this run, without secrets.</summary>
    public required string Blueprint { get; set; }

    /// <summary>What happened to each package, as JSON.</summary>
    public required string Items { get; set; }

    public string? Error { get; set; }

    [MaxLength(256)]
    public string? StartedBy { get; set; }

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    public DateTime? FinishedAt { get; set; }
}
