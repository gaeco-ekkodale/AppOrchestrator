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

public class StackRevisionRepository(AppOrchestratorDbContext db) : IStackRevisionRepository
{
    public Task<StackRevision?> GetLatestAsync(Guid stackId, CancellationToken ct)
        => db.StackRevisions
            .AsNoTracking()
            .Where(r => r.StackId == stackId)
            .OrderByDescending(r => r.Number)
            .FirstOrDefaultAsync(ct);

    public Task<List<StackRevision>> ListAsync(Guid stackId, CancellationToken ct)
        => db.StackRevisions
            .AsNoTracking()
            .Where(r => r.StackId == stackId)
            .OrderByDescending(r => r.Number)
            .ToListAsync(ct);

    public async Task<HashSet<Guid>> ListStackIdsWithRevisionsAsync(CancellationToken ct)
        => (await db.StackRevisions.Select(r => r.StackId).Distinct().ToListAsync(ct)).ToHashSet();

    public async Task<StackRevision> AddAsync(StackRevision revision, int keep, CancellationToken ct)
    {
        // One operation per stack at a time, so nothing else numbers a revision of this stack
        // between the read and the insert.
        var newest = await db.StackRevisions
            .Where(r => r.StackId == revision.StackId)
            .MaxAsync(r => (int?)r.Number, ct) ?? 0;

        revision.Number = newest + 1;
        await db.StackRevisions.AddAsync(revision, ct);

        if (keep > 0)
        {
            var expired = await db.StackRevisions
                .Where(r => r.StackId == revision.StackId && r.Number <= revision.Number - keep)
                .ToListAsync(ct);
            db.StackRevisions.RemoveRange(expired);
        }

        await db.SaveChangesAsync(ct);
        db.Entry(revision).State = EntityState.Detached;
        return revision;
    }

    public async Task DeleteAsync(long id, CancellationToken ct)
    {
        var revision = await db.StackRevisions.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (revision is null) return;

        db.StackRevisions.Remove(revision);
        await db.SaveChangesAsync(ct);
    }
}
