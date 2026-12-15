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
/// Abstract base for every persisted stack (registry-managed or custom compose).
/// Uses EF Core TPH (Table-Per-Hierarchy) with a <c>StackType</c> discriminator column.
/// </summary>
public abstract class Stack
{
    /// <summary>
    /// Primary key of the stack entity.
    /// </summary>
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// User-facing stack name.
    /// </summary>
    [Required, MaxLength(256)]
    public required string StackName { get; set; }

    /// <summary>
    /// Docker Compose project name derived from <see cref="StackName"/>.
    /// </summary>
    [Required, MaxLength(128)]
    public required string DockerProjectName { get; set; }

    /// <summary>
    /// Foreign key to the network this stack belongs to (the Docker network name).
    ///
    /// Every stack the API creates has one: the environment is required on the way in and has
    /// to exist, and <see cref="Api.Shared.Utils.ProjectName.FromStackName"/> refuses to derive
    /// a project name without it. The property stays nullable because the column is, so rows
    /// written before that rule are still readable — and because an empty string is not "no
    /// network" but a pointer at a network named "", which no foreign key will accept.
    /// </summary>
    [MaxLength(256)]
    public string? NetworkName { get; set; }


    /// <summary>
    /// Navigation property to the network this stack belongs to.
    /// </summary>
    public Network? Network { get; set; }

    /// <summary>
    /// UTC timestamp when the stack entry was created.
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// UTC timestamp of the last metadata update.
    /// </summary>
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// The environment's <see cref="Network.VariablesVersion"/> as of this stack's last
    /// successful deployment.
    ///
    /// Differs from the environment's current version exactly when the stack is running with
    /// shared variables that have since been changed. <c>null</c> for stacks deployed before
    /// this was tracked, which reads as "unknown, assume drifted" - the honest answer.
    /// </summary>
    public int? DeployedNetworkVariablesVersion { get; set; }

    /// <summary>UTC timestamp of the last successful deployment, or <c>null</c> if never.</summary>
    public DateTime? LastDeployedAt { get; set; }

    /// <summary>A protected stack cannot be deleted, nor its data, until the protection is lifted.</summary>
    public bool IsProtected { get; set; }

    /// <summary>The project whose blueprint manages this stack, if any. At most one.</summary>
    [MaxLength(100)]
    public string? BlueprintProject { get; set; }
}