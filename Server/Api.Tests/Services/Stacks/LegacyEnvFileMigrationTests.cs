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
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

public class LegacyEnvFileMigrationTests
{
    private readonly IStackRepository _stacks = Substitute.For<IStackRepository>();
    private readonly IStackRevisionRepository _revisions = Substitute.For<IStackRevisionRepository>();
    private readonly IStackValuesService _values = Substitute.For<IStackValuesService>();
    private readonly IFileService _files = Substitute.For<IFileService>();

    private readonly CustomStack _old = new() { Id = Guid.NewGuid(), StackName = "old", DockerProjectName = "orch-old" };
    private readonly CustomStack _new = new() { Id = Guid.NewGuid(), StackName = "new", DockerProjectName = "orch-new" };

    public LegacyEnvFileMigrationTests()
    {
        _stacks.ListAsync(Arg.Any<CancellationToken>()).Returns([_old, _new]);
        _revisions.ListStackIdsWithRevisionsAsync(Arg.Any<CancellationToken>()).Returns([_new.Id]);
        _files.GetInternalWorkspacePath(Arg.Any<string>()).Returns(call => "/ws/" + call.Arg<string>());
    }

    [Fact]
    public async Task TakesTheValuesOver_ThenDeletesTheFile()
    {
        _files.ReadLegacyEnvFileAsync("/ws/orch-old", Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["A"] = "1" });

        await CreateSut().StartAsync(TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _values.RecordAsync(_old, StackRevisionReason.Adopted,
                Arg.Is<IReadOnlyDictionary<string, string>>(v => v["A"] == "1"),
                Arg.Any<string?>(), Arg.Any<CancellationToken>());
            _files.DeleteLegacyEnvFile("/ws/orch-old");
        });
    }

    [Fact]
    public async Task LeavesTheValuesOfAStackWithRevisionsAlone()
    {
        await CreateSut().StartAsync(TestContext.Current.CancellationToken);

        await _values.DidNotReceive().RecordAsync(
            _new, Arg.Any<StackRevisionReason>(), Arg.Any<IReadOnlyDictionary<string, string>>(),
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
        await _files.DidNotReceive().ReadLegacyEnvFileAsync("/ws/orch-new", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepsTheFile_WhenTheValuesCouldNotBeStored_AndCarriesOnWithTheNextStack()
    {
        _values.RecordAsync(_old, Arg.Any<StackRevisionReason>(), Arg.Any<IReadOnlyDictionary<string, string>>(),
                Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("db down"));

        await CreateSut().StartAsync(TestContext.Current.CancellationToken);

        _files.DidNotReceive().DeleteLegacyEnvFile("/ws/orch-old");
        _files.Received(1).DeleteLegacyEnvFile("/ws/orch-new");
    }

    private LegacyEnvFileMigration CreateSut()
    {
        var services = new ServiceCollection()
            .AddSingleton(_stacks)
            .AddSingleton(_revisions)
            .AddSingleton(_values)
            .AddSingleton(_files)
            .BuildServiceProvider();

        return new LegacyEnvFileMigration(
            services.GetRequiredService<IServiceScopeFactory>(),
            Substitute.For<ILogger<LegacyEnvFileMigration>>());
    }
}
