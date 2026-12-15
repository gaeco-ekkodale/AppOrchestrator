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

public class ProjectRepository(AppOrchestratorDbContext db) : IProjectRepository
{
    public Task<Project?> GetAsync(string name, CancellationToken ct)
        => db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Name == name, ct);

    public Task<List<Project>> ListAsync(CancellationToken ct)
        => db.Projects.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);

    public async Task SaveAsync(Project project, CancellationToken ct)
    {
        var stored = await db.Projects.FirstOrDefaultAsync(p => p.Name == project.Name, ct);
        if (stored is null)
            await db.Projects.AddAsync(project, ct);
        else
            db.Entry(stored).CurrentValues.SetValues(project);

        await db.SaveChangesAsync(ct);
        db.Entry(stored ?? project).State = EntityState.Detached;
    }
}

public class BlueprintRunRepository(AppOrchestratorDbContext db) : IBlueprintRunRepository
{
    public async Task AddAsync(BlueprintRun run, CancellationToken ct)
    {
        await db.BlueprintRuns.AddAsync(run, ct);
        await db.SaveChangesAsync(ct);
        db.Entry(run).State = EntityState.Detached;
    }

    public async Task UpdateAsync(BlueprintRun run, CancellationToken ct)
    {
        var stored = await db.BlueprintRuns.FirstAsync(r => r.Id == run.Id, ct);
        db.Entry(stored).CurrentValues.SetValues(run);
        await db.SaveChangesAsync(ct);
        db.Entry(stored).State = EntityState.Detached;
    }

    public Task<BlueprintRun?> GetAsync(Guid id, CancellationToken ct)
        => db.BlueprintRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<List<BlueprintRun>> ListForProjectAsync(string projectName, int limit, CancellationToken ct)
        => db.BlueprintRuns.AsNoTracking()
            .Where(r => r.ProjectName == projectName)
            .OrderByDescending(r => r.StartedAt)
            .Take(limit)
            .ToListAsync(ct);
}
