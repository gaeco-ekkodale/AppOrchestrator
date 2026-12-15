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

public interface IOperationRecordRepository
{
    /// <summary>Inserts the record or replaces the stored one with the same id.</summary>
    Task UpsertAsync(OperationRecord record, CancellationToken ct);

    Task<OperationRecord?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Newest first.</summary>
    Task<List<OperationRecord>> ListForProjectAsync(string projectName, int limit, CancellationToken ct);

    /// <summary>Records in one of <paramref name="states"/> that nobody has released yet.</summary>
    Task<List<OperationRecord>> ListUnreleasedAsync(IReadOnlyCollection<string> states, CancellationToken ct);

    /// <summary>Moves the history of a project to its new name.</summary>
    Task RenameProjectAsync(string oldProjectName, string newProjectName, CancellationToken ct);

    /// <summary>Deletes finished records older than <paramref name="cutoff"/>, except unreleased interrupted ones.</summary>
    Task<int> DeleteFinishedBeforeAsync(DateTime cutoff, string interruptedState, CancellationToken ct);
}
