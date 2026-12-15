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
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.AppOrchestrator.Infrastructure.Repositories;

public class OpenDeploymentRepository(AppOrchestratorDbContext db) : IOpenDeploymentRepository
{
    public async Task UpsertAsync(OpenDeployment deployment, CancellationToken ct)
    {
        var stored = await db.OpenDeployments.FirstOrDefaultAsync(
            d => d.DeploymentId == deployment.DeploymentId && d.ProjectName == deployment.ProjectName, ct);
        if (stored is null)
            await db.OpenDeployments.AddAsync(deployment, ct);
        else
            db.Entry(stored).CurrentValues.SetValues(deployment);

        await db.SaveChangesAsync(ct);

        // Only the own entry: the caller's stack stays tracked for the save at the end of its update.
        db.Entry(stored ?? deployment).State = EntityState.Detached;
    }

    public Task<List<OpenDeployment>> ListByDeploymentAsync(Guid deploymentId, CancellationToken ct)
        => db.OpenDeployments.AsNoTracking()
            .Where(d => d.DeploymentId == deploymentId)
            .OrderBy(d => d.PreparedAt)
            .ToListAsync(ct);

    public Task<List<OpenDeployment>> ListByOperationAsync(Guid operationId, CancellationToken ct)
        => db.OpenDeployments.AsNoTracking()
            .Where(d => d.OperationId == operationId)
            .OrderBy(d => d.PreparedAt)
            .ToListAsync(ct);

    public async Task DeleteAsync(Guid deploymentId, string projectName, CancellationToken ct)
    {
        var stored = await db.OpenDeployments.FirstOrDefaultAsync(
            d => d.DeploymentId == deploymentId && d.ProjectName == projectName, ct);
        if (stored is null) return;

        db.OpenDeployments.Remove(stored);
        await db.SaveChangesAsync(ct);
    }
}
