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

public interface IProjectRepository
{
    Task<Project?> GetAsync(string name, CancellationToken ct);

    Task<List<Project>> ListAsync(CancellationToken ct);

    /// <summary>Inserts the project or replaces the stored one with the same name.</summary>
    Task SaveAsync(Project project, CancellationToken ct);
}

public interface IBlueprintRunRepository
{
    Task AddAsync(BlueprintRun run, CancellationToken ct);

    Task UpdateAsync(BlueprintRun run, CancellationToken ct);

    Task<BlueprintRun?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Newest first.</summary>
    Task<List<BlueprintRun>> ListForProjectAsync(string projectName, int limit, CancellationToken ct);
}
