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

namespace Gaeco.AppOrchestrator.Domain.Repositories;

public interface IOpenDeploymentRepository
{
    /// <summary>Inserts the entry or replaces the one with the same deployment id and project.</summary>
    Task UpsertAsync(OpenDeployment deployment, CancellationToken ct);

    Task<List<OpenDeployment>> ListByDeploymentAsync(Guid deploymentId, CancellationToken ct);

    /// <summary>Entries the operation last worked on.</summary>
    Task<List<OpenDeployment>> ListByOperationAsync(Guid operationId, CancellationToken ct);

    Task DeleteAsync(Guid deploymentId, string projectName, CancellationToken ct);
}
