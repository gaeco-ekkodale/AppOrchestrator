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

public class OperationRecordRepository(AppOrchestratorDbContext db) : IOperationRecordRepository
{
    public async Task UpsertAsync(OperationRecord record, CancellationToken ct)
    {
        var stored = await db.OperationRecords.FirstOrDefaultAsync(r => r.Id == record.Id, ct);
        if (stored is null)
            await db.OperationRecords.AddAsync(record, ct);
        else
            db.Entry(stored).CurrentValues.SetValues(record);

        await db.SaveChangesAsync(ct);
        db.Entry(stored ?? record).State = EntityState.Detached;
    }

    public Task<OperationRecord?> GetAsync(Guid id, CancellationToken ct)
        => db.OperationRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<List<OperationRecord>> ListForProjectAsync(string projectName, int limit, CancellationToken ct)
        => db.OperationRecords
            .AsNoTracking()
            .Where(r => r.ProjectName == projectName)
            .OrderByDescending(r => r.EnqueuedAt)
            .Take(limit)
            .ToListAsync(ct);

    public Task<List<OperationRecord>> ListUnreleasedAsync(IReadOnlyCollection<string> states, CancellationToken ct)
        => db.OperationRecords
            .AsNoTracking()
            .Where(r => states.Contains(r.State) && r.ReleasedAt == null)
            .ToListAsync(ct);

    public async Task RenameProjectAsync(string oldProjectName, string newProjectName, CancellationToken ct)
    {
        var records = await db.OperationRecords.Where(r => r.ProjectName == oldProjectName).ToListAsync(ct);
        foreach (var record in records)
            record.ProjectName = newProjectName;

        await db.SaveChangesAsync(ct);
        foreach (var record in records)
            db.Entry(record).State = EntityState.Detached;
    }

    public async Task<int> DeleteFinishedBeforeAsync(DateTime cutoff, string interruptedState, CancellationToken ct)
    {
        var expired = await db.OperationRecords
            .Where(r => r.FinishedAt != null && r.FinishedAt < cutoff)
            .Where(r => r.State != interruptedState || r.ReleasedAt != null)
            .ToListAsync(ct);

        db.OperationRecords.RemoveRange(expired);
        await db.SaveChangesAsync(ct);
        return expired.Count;
    }
}
