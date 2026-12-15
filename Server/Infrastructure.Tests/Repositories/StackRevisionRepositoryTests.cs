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

public class StackRevisionRepositoryTests
{
    private readonly Guid _stackId = Guid.NewGuid();

    [Fact]
    public async Task AddAsync_NumbersRevisionsPerStack_AndTheNewestIsLatest()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new StackRevisionRepository(db);
        var ct = TestContext.Current.CancellationToken;

        await sut.AddAsync(Revision(_stackId, ("A", "1")), keep: 0, ct);
        await sut.AddAsync(Revision(_stackId, ("A", "2")), keep: 0, ct);
        var other = await sut.AddAsync(Revision(Guid.NewGuid(), ("B", "x")), keep: 0, ct);

        var latest = await sut.GetLatestAsync(_stackId, ct);
        latest.ShouldNotBeNull();
        latest.Number.ShouldBe(2);
        latest.Values["A"].ShouldBe("2");
        other.Number.ShouldBe(1);
    }

    [Fact]
    public async Task AddAsync_DropsTheOldestBeyondTheRetention()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new StackRevisionRepository(db);
        var ct = TestContext.Current.CancellationToken;

        for (var i = 1; i <= 5; i++)
            await sut.AddAsync(Revision(_stackId, ("N", i.ToString())), keep: 3, ct);

        var all = await sut.ListAsync(_stackId, ct);
        all.Select(r => r.Number).ShouldBe([5, 4, 3]);
    }

    [Fact]
    public async Task DeleteAsync_MakesThePreviousRevisionLatestAgain()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new StackRevisionRepository(db);
        var ct = TestContext.Current.CancellationToken;

        await sut.AddAsync(Revision(_stackId, ("A", "old")), keep: 0, ct);
        var failed = await sut.AddAsync(Revision(_stackId, ("A", "new")), keep: 0, ct);

        await sut.DeleteAsync(failed.Id, ct);

        (await sut.GetLatestAsync(_stackId, ct))!.Values["A"].ShouldBe("old");
    }

    [Fact]
    public async Task ListStackIdsWithRevisionsAsync_ReturnsEachStackOnce()
    {
        await using var db = RepositoryTestDbContextFactory.Create();
        var sut = new StackRevisionRepository(db);
        var ct = TestContext.Current.CancellationToken;

        await sut.AddAsync(Revision(_stackId), keep: 0, ct);
        await sut.AddAsync(Revision(_stackId), keep: 0, ct);

        (await sut.ListStackIdsWithRevisionsAsync(ct)).ShouldBe([_stackId]);
    }

    private static StackRevision Revision(Guid stackId, params (string Key, string Value)[] values) => new()
    {
        StackId = stackId,
        Reason = StackRevisionReason.ValuesChanged,
        Values = values.ToDictionary(v => v.Key, v => v.Value)
    };
}
