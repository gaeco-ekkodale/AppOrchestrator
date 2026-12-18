// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Options;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Services.Operations;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Security.Claims;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Operations;

/// <summary>Operations are stored, survive a restart, and lock a stack left half done.</summary>
public class OperationPersistenceTests
{
    private readonly IOperationJournal _journal = Substitute.For<IOperationJournal>();
    private readonly OperationRegistry _registry;

    public OperationPersistenceTests()
    {
        _registry = new OperationRegistry(
            new OperationEventBus(Substitute.For<ILogger<OperationEventBus>>()),
            _journal,
            Substitute.For<ILogger<OperationRegistry>>());
    }

    [Fact]
    public void EveryChange_IsJournaled_WithWhoStartedIt()
    {
        var operation = _registry.Reserve(OperationKind.UpdateStack, "my-stack", "My Stack", "alice").Operation!;
        _registry.MarkRunning(operation.Id);

        _journal.Received(1).Record(Arg.Is<OperationDTO>(o => o.State == OperationState.Queued && o.RequestedBy == "alice"), null);
        _journal.Received(1).Record(Arg.Is<OperationDTO>(o => o.State == OperationState.Running), null);
    }

    [Fact]
    public void AFailure_IsJournaledWithItsTranscript_ASuccessWithout()
    {
        var failed = _registry.Reserve(OperationKind.UpdateStack, "a", null).Operation!;
        _registry.AppendLog(failed.Id, "stderr", "pull access denied");
        _registry.MarkFailed(failed.Id, "boom");

        var succeeded = _registry.Reserve(OperationKind.UpdateStack, "b", null).Operation!;
        _registry.AppendLog(succeeded.Id, "stdout", "pulled");
        _registry.MarkSucceeded(succeeded.Id, null);

        _journal.Received(1).Record(
            Arg.Is<OperationDTO>(o => o.Id == failed.Id && o.State == OperationState.Failed),
            Arg.Is<IReadOnlyList<OperationLogLine>>(log => log.Single().Text == "pull access denied"));
        _journal.Received(1).Record(
            Arg.Is<OperationDTO>(o => o.Id == succeeded.Id && o.State == OperationState.Succeeded), null);
    }

    [Fact]
    public void AnInterruptedOperation_LocksItsStack_UntilReleased()
    {
        var interrupted = Interrupted("my-stack");
        _registry.RestoreInterrupted(interrupted, []);

        var refused = _registry.Reserve(OperationKind.StartStack, "my-stack", null);
        Assert.False(refused.Succeeded);
        Assert.Equal(interrupted.Id, refused.ConflictingOperationId);

        Assert.Equal(ReleaseResult.Released, _registry.ReleaseInterrupted(interrupted.Id));
        Assert.True(_registry.Reserve(OperationKind.StartStack, "my-stack", null).Succeeded);

        _journal.Received(1).Record(Arg.Is<OperationDTO>(o => o.Id == interrupted.Id && o.ReleasedAt != null),
            Arg.Any<IReadOnlyList<OperationLogLine>?>());
    }

    [Fact]
    public void ReleasingTwice_OrAnythingButAnInterruptedOperation_IsRefused()
    {
        var interrupted = Interrupted("a");
        _registry.RestoreInterrupted(interrupted, []);
        _registry.ReleaseInterrupted(interrupted.Id);

        var running = _registry.Reserve(OperationKind.StartStack, "b", null).Operation!;

        Assert.Equal(ReleaseResult.NotInterrupted, _registry.ReleaseInterrupted(interrupted.Id));
        Assert.Equal(ReleaseResult.NotInterrupted, _registry.ReleaseInterrupted(running.Id));
        Assert.Equal(ReleaseResult.NotFound, _registry.ReleaseInterrupted(Guid.NewGuid()));
    }

    [Fact]
    public void Pruning_KeepsAnUnreleasedInterruptedOperation()
    {
        var interrupted = Interrupted("my-stack");
        interrupted.FinishedAt = DateTime.UtcNow.AddDays(-2);
        _registry.RestoreInterrupted(interrupted, []);

        _registry.Prune(DateTime.UtcNow);

        Assert.NotNull(_registry.Get(interrupted.Id));
    }

    [Fact]
    public async Task Recovery_MarksWhatWasQueuedOrRunningAsInterrupted_AndLocksItsStack()
    {
        var running = Record("stack-a", OperationState.Running);
        var alreadyInterrupted = Record("stack-b", OperationState.Interrupted);
        alreadyInterrupted.Log = """[{"OperationId":"00000000-0000-0000-0000-000000000000","Index":4,"Stream":"stderr","Text":"half way","Timestamp":"2026-11-01T00:00:00Z"}]""";

        var records = Substitute.For<IOperationRecordRepository>();
        records.ListUnreleasedAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([running, alreadyInterrupted]);

        await Recovery(records).StartAsync(TestContext.Current.CancellationToken);

        await records.Received(1).UpsertAsync(
            Arg.Is<OperationRecord>(r => r.Id == running.Id && r.State == "Interrupted" &&
                                         r.Error == OperationRecovery.InterruptedMessage && r.FinishedAt != null),
            Arg.Any<CancellationToken>());
        await records.DidNotReceive().UpsertAsync(
            Arg.Is<OperationRecord>(r => r.Id == alreadyInterrupted.Id), Arg.Any<CancellationToken>());

        Assert.Equal(OperationState.Interrupted, _registry.Get(running.Id)!.State);
        Assert.False(_registry.Reserve(OperationKind.StartStack, "stack-a", null).Succeeded);
        Assert.False(_registry.Reserve(OperationKind.StartStack, "stack-b", null).Succeeded);
        Assert.Equal("half way", _registry.GetLog(alreadyInterrupted.Id).Single().Text);
    }

    [Fact]
    public async Task Recovery_PrunesTheHistory_ButNotUnreleasedInterruptions()
    {
        var records = Substitute.For<IOperationRecordRepository>();
        records.ListUnreleasedAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        await Recovery(records, TimeSpan.FromDays(30)).StartAsync(TestContext.Current.CancellationToken);

        await records.Received(1).DeleteFinishedBeforeAsync(
            Arg.Is<DateTime>(d => d < DateTime.UtcNow.AddDays(-29) && d > DateTime.UtcNow.AddDays(-31)),
            "Interrupted",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Mapper_RoundTripsAnOperation_AndItsTranscript()
    {
        var operation = Interrupted("my-stack");
        operation.RequestedBy = "alice";
        var log = new List<OperationLogLine> { new() { Index = 3, Stream = "stderr", Text = "x" } };

        var record = OperationRecordMapper.ToRecord(operation, log);
        var back = OperationRecordMapper.ToDto(record, Guid.Empty)!;

        Assert.Equal(operation.Kind, back.Kind);
        Assert.Equal(operation.State, back.State);
        Assert.Equal("alice", back.RequestedBy);
        Assert.Equal("x", OperationRecordMapper.ReadLog(record).Single().Text);
    }

    [Fact]
    public void Mapper_SkipsARecordOfAnUnknownKind()
    {
        var record = Record("x", OperationState.Failed);
        record.Kind = "SomethingRemoved";

        Assert.Null(OperationRecordMapper.ToDto(record, Guid.Empty));
    }

    [Fact]
    public async Task TheLauncher_TellsHowToReleaseAnInterruptedStack()
    {
        var interrupted = Interrupted("my-stack");
        _registry.RestoreInterrupted(interrupted, []);
        var actor = Substitute.For<ICurrentActor>();
        var launcher = new OperationLauncher(
            _registry, Substitute.For<IOperationQueue>(), actor, Substitute.For<ILogger<OperationLauncher>>());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            launcher.LaunchAsync(OperationKind.StartStack, "my-stack", null, new StartStackCommand("my-stack"),
                TestContext.Current.CancellationToken));

        Assert.Contains($"/api/operations/{interrupted.Id}/release", ex.Message);
    }

    [Fact]
    public void TheCurrentActor_IsTheSignedInUser_UntilAnOperationActsForSomeoneElse()
    {
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test"))
            }
        };
        var actor = new CurrentActor(http);

        Assert.Equal("alice", actor.Name);

        actor.ActAs(null);
        Assert.Null(actor.Name);
    }

    private OperationRecovery Recovery(IOperationRecordRepository records, TimeSpan? retention = null)
    {
        var services = new ServiceCollection().AddSingleton(records).BuildServiceProvider();
        return new OperationRecovery(
            services.GetRequiredService<IServiceScopeFactory>(),
            _registry,
            new Gaeco.AppOrchestrator.Api.Services.Backups.BackupStore(
                Options.Create(new OrchestratorOptions { BackupRoot = Path.Combine(Path.GetTempPath(), "orch-recovery", Guid.NewGuid().ToString("N")) }),
                Substitute.For<ILogger<Gaeco.AppOrchestrator.Api.Services.Backups.BackupStore>>()),
            Options.Create(new OrchestratorOptions { OperationHistoryRetention = retention ?? TimeSpan.FromDays(90) }),
            Substitute.For<ILogger<OperationRecovery>>());
    }

    private static OperationDTO Interrupted(string project) => new()
    {
        Id = Guid.NewGuid(),
        Kind = OperationKind.UpdateStack,
        State = OperationState.Interrupted,
        ProjectName = project,
        EnqueuedAt = DateTime.UtcNow.AddMinutes(-5),
        FinishedAt = DateTime.UtcNow
    };

    private static OperationRecord Record(string project, OperationState state) => new()
    {
        Id = Guid.NewGuid(),
        Kind = nameof(OperationKind.UpdateStack),
        State = state.ToString(),
        ProjectName = project,
        EnqueuedAt = DateTime.UtcNow.AddMinutes(-5)
    };
}
