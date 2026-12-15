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
/// The stored history of one operation. The live state is held in memory while the server
/// runs; this record is what survives a restart.
/// </summary>
public class OperationRecord
{
    [Key]
    public Guid Id { get; set; }

    [Required, MaxLength(50)]
    public required string Kind { get; set; }

    [Required, MaxLength(50)]
    public required string State { get; set; }

    [Required, MaxLength(128)]
    public required string ProjectName { get; set; }

    [MaxLength(256)]
    public string? StackName { get; set; }

    [MaxLength(256)]
    public string? RequestedBy { get; set; }

    /// <summary>Further projects the operation held, as JSON array.</summary>
    public string? AlsoClaimed { get; set; }

    [MaxLength(500)]
    public string? Step { get; set; }

    public DateTime EnqueuedAt { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public string? Error { get; set; }

    /// <summary>Transcript as JSON, kept for operations that did not succeed.</summary>
    public string? Log { get; set; }

    /// <summary>
    /// When an operator released the stack of an interrupted operation. Until then the stack
    /// stays locked, also across restarts.
    /// </summary>
    public DateTime? ReleasedAt { get; set; }
}
