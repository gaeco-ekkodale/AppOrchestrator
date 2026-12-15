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

public interface IStackRevisionRepository
{
    /// <summary>The revision in effect, or <c>null</c> when the stack has none yet.</summary>
    Task<StackRevision?> GetLatestAsync(Guid stackId, CancellationToken ct);

    /// <summary>All revisions of a stack, newest first.</summary>
    Task<List<StackRevision>> ListAsync(Guid stackId, CancellationToken ct);

    /// <summary>Stack ids that have at least one revision.</summary>
    Task<HashSet<Guid>> ListStackIdsWithRevisionsAsync(CancellationToken ct);

    /// <summary>
    /// Stores <paramref name="revision"/> as the newest one, numbering it after the current
    /// newest, and drops the oldest beyond <paramref name="keep"/>.
    /// </summary>
    Task<StackRevision> AddAsync(StackRevision revision, int keep, CancellationToken ct);

    Task DeleteAsync(long id, CancellationToken ct);
}
