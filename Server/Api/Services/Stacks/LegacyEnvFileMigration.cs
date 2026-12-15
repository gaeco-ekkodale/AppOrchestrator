// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;

namespace Gaeco.AppOrchestrator.Api.Services.Stacks;

/// <summary>
/// Takes the values of stacks deployed by an older version over from their workspace
/// <c>.env</c> into the database, then deletes the file.
///
/// Runs once at startup, before any operation: a stack without a revision would otherwise be
/// started without its values. The file is only deleted after its values are stored.
/// </summary>
public sealed class LegacyEnvFileMigration(
    IServiceScopeFactory scopeFactory,
    ILogger<LegacyEnvFileMigration> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var stacks = scope.ServiceProvider.GetRequiredService<IStackRepository>();
        var revisions = scope.ServiceProvider.GetRequiredService<IStackRevisionRepository>();
        var values = scope.ServiceProvider.GetRequiredService<IStackValuesService>();
        var files = scope.ServiceProvider.GetRequiredService<IFileService>();

        var withRevision = await revisions.ListStackIdsWithRevisionsAsync(cancellationToken);

        foreach (var stack in await stacks.ListAsync(cancellationToken))
        {
            var workspacePath = files.GetInternalWorkspacePath(stack.DockerProjectName);

            try
            {
                if (!withRevision.Contains(stack.Id))
                {
                    var legacy = await files.ReadLegacyEnvFileAsync(workspacePath, cancellationToken) ?? [];
                    await values.RecordAsync(stack, StackRevisionReason.Adopted, legacy, ct: cancellationToken);
                    logger.LogInformation(
                        "Took over {Count} values of {Project} from its .env.", legacy.Count, stack.DockerProjectName);
                }

                files.DeleteLegacyEnvFile(workspacePath);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One broken workspace must not keep the others from being taken over. This one
                // keeps its .env and is tried again at the next start.
                logger.LogError(ex, "Could not take over the .env of {Project}.", stack.DockerProjectName);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
