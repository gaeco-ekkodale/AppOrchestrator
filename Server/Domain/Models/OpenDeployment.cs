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
/// A stack whose lifecycle hooks were asked before a deploy and have not yet heard how it ended.
/// Survives a restart, so an operator can retry or reset an interrupted deployment.
/// </summary>
public class OpenDeployment
{
    /// <summary>The transaction id the hooks know. Stays the same when the deployment is retried.</summary>
    public Guid DeploymentId { get; set; }

    [MaxLength(128)]
    public required string ProjectName { get; set; }

    /// <summary>The operation that last worked on it.</summary>
    public Guid OperationId { get; set; }

    [MaxLength(256)]
    public required string StackName { get; set; }

    [MaxLength(256)]
    public required string NetworkName { get; set; }

    [MaxLength(256)]
    public string? PackageId { get; set; }

    /// <summary>
    /// Names of the hooks that took part, comma separated; <c>null</c> while they are being asked,
    /// which counts as all of them.
    /// </summary>
    [MaxLength(1000)]
    public string? Hooks { get; set; }

    public DateTime PreparedAt { get; set; }
}
