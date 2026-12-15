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
using Gaeco.AppOrchestrator.Infrastructure.Repositories;
using Shouldly;

namespace Gaeco.AppOrchestrator.Infrastructure.Tests.Repositories;

public class OperationRecordRepositoryTests
{
    [Fact]
    public async Task UpsertAsync_InsertsFirst_ThenReplaces()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new OperationRecordRepository(db);
        var ct = TestContext.Current.CancellationToken;
        var record = Record("a", "Queued");

        await sut.UpsertAsync(record, ct);
        await sut.UpsertAsync(Copy(record, "Failed", error: "boom"), ct);

        var stored = await sut.GetAsync(record.Id, ct);
        stored.ShouldNotBeNull();
        stored.State.ShouldBe("Failed");
        stored.Error.ShouldBe("boom");
    }

    [Fact]
    public async Task ListUnreleasedAsync_LeavesOutReleasedAndOtherStates()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new OperationRecordRepository(db);
        var ct = TestContext.Current.CancellationToken;

        var running = Record("a", "Running");
        var released = Record("b", "Interrupted", releasedAt: DateTime.UtcNow);
        var succeeded = Record("c", "Succeeded");
        foreach (var r in new[] { running, released, succeeded })
            await sut.UpsertAsync(r, ct);

        var unreleased = await sut.ListUnreleasedAsync(["Running", "Interrupted"], ct);

        unreleased.Select(r => r.Id).ShouldBe([running.Id]);
    }

    [Fact]
    public async Task DeleteFinishedBeforeAsync_KeepsUnreleasedInterruptions_AndRecentOnes()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new OperationRecordRepository(db);
        var ct = TestContext.Current.CancellationToken;
        var old = DateTime.UtcNow.AddDays(-100);

        var expired = Record("a", "Succeeded", finishedAt: old);
        var stuck = Record("b", "Interrupted", finishedAt: old);
        var recent = Record("c", "Failed", finishedAt: DateTime.UtcNow);
        foreach (var r in new[] { expired, stuck, recent })
            await sut.UpsertAsync(r, ct);

        var removed = await sut.DeleteFinishedBeforeAsync(DateTime.UtcNow.AddDays(-90), "Interrupted", ct);

        removed.ShouldBe(1);
        (await sut.GetAsync(expired.Id, ct)).ShouldBeNull();
        (await sut.GetAsync(stuck.Id, ct)).ShouldNotBeNull();
        (await sut.GetAsync(recent.Id, ct)).ShouldNotBeNull();
    }

    [Fact]
    public async Task ListForProjectAsync_ReturnsNewestFirst_UpToTheLimit()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new OperationRecordRepository(db);
        var ct = TestContext.Current.CancellationToken;

        for (var i = 0; i < 3; i++)
        {
            var r = Record("a", "Succeeded");
            r.EnqueuedAt = DateTime.UtcNow.AddMinutes(i);
            await sut.UpsertAsync(r, ct);
        }
        await sut.UpsertAsync(Record("other", "Succeeded"), ct);

        var history = await sut.ListForProjectAsync("a", 2, ct);

        history.Count.ShouldBe(2);
        history[0].EnqueuedAt.ShouldBeGreaterThan(history[1].EnqueuedAt);
    }

    private static OperationRecord Record(string project, string state, DateTime? finishedAt = null, DateTime? releasedAt = null) => new()
    {
        Id = Guid.NewGuid(),
        Kind = "UpdateStack",
        State = state,
        ProjectName = project,
        EnqueuedAt = DateTime.UtcNow,
        FinishedAt = finishedAt,
        ReleasedAt = releasedAt
    };

    private static OperationRecord Copy(OperationRecord r, string state, string? error = null) => new()
    {
        Id = r.Id,
        Kind = r.Kind,
        State = state,
        ProjectName = r.ProjectName,
        EnqueuedAt = r.EnqueuedAt,
        Error = error
    };
}
