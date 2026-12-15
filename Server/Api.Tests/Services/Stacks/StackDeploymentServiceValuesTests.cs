// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Exceptions;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

/// <summary>How the deployment service keeps a stack's values in the database.</summary>
public class StackDeploymentServiceValuesTests
{
    private readonly IStackRepository _stacks = Substitute.For<IStackRepository>();
    private readonly IFileService _files = Substitute.For<IFileService>();
    private readonly IComposeOperationExecutor _compose = Substitute.For<IComposeOperationExecutor>();
    private readonly IStackValuesService _values = Substitute.For<IStackValuesService>();
    private readonly IDockerProjectService _docker = Substitute.For<IDockerProjectService>();
    private readonly IStackRenamer _renamer = Substitute.For<IStackRenamer>();
    private readonly StackRevision _recorded = new() { Id = 7 };

    private readonly CustomStack _stack = new()
    {
        Id = Guid.NewGuid(),
        StackName = "demo",
        DockerProjectName = "orch-prod-demo",
        NetworkName = "prod"
    };

    public StackDeploymentServiceValuesTests()
    {
        _stacks.GetAsync("orch-prod-demo", Arg.Any<CancellationToken>()).Returns(_stack);
        _files.GetInternalWorkspacePath(Arg.Any<string>()).Returns(call => "/ws/" + call.Arg<string>());
        _values.RecordAsync(Arg.Any<Stack>(), Arg.Any<StackRevisionReason>(),
                Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_recorded);
    }

    [Fact]
    public async Task ChangingValues_RecordsThemBeforeComposeUp()
    {
        var values = new Dictionary<string, string> { ["A"] = "2" };

        await CreateSut().UpdateAsync(
            new UpdateStackCommand("orch-prod-demo", null, null, values, null), progress: null,
            TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _values.RecordAsync(_stack, StackRevisionReason.ValuesChanged, values, Arg.Any<string?>(), Arg.Any<CancellationToken>());
            _compose.ExecuteUpAsync("/ws/orch-prod-demo", "orch-prod-demo", "prod", Arg.Any<string>(),
                Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task ChangingValues_ThatFailToDeploy_LeavesThePreviousValuesInEffect()
    {
        _compose.ExecuteUpAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DockerOperationException("orch-prod-demo", "up -d", "boom"));

        await Assert.ThrowsAsync<DockerOperationException>(() => CreateSut().UpdateAsync(
            new UpdateStackCommand("orch-prod-demo", null, null, new Dictionary<string, string> { ["A"] = "2" }, null),
            progress: null, TestContext.Current.CancellationToken));

        await _values.Received(1).DiscardAsync(_recorded, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangingTheDisplayName_KeepsTheProject()
    {
        await CreateSut().UpdateAsync(
            new UpdateStackCommand("orch-prod-demo", "Demo App", null, null, null), progress: null,
            TestContext.Current.CancellationToken);

        Assert.Equal("Demo App", _stack.StackName);
        Assert.Equal("orch-prod-demo", _stack.DockerProjectName);
        await _renamer.DidNotReceiveWithAnyArgs().RenameAsync(default!, default!, default);
    }

    [Fact]
    public async Task MovingToAnotherEnvironment_RenamesWithTheSameSlug_BeforeComposeUp()
    {
        var calls = new List<string>();
        _renamer.When(r => r.RenameAsync(Arg.Any<Stack>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(call => calls.Add("rename " + call.ArgAt<string>(1)));
        _compose.When(c => c.ExecuteUpAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<bool>(), Arg.Any<IProgress<ComposeOutputLine>?>(), Arg.Any<CancellationToken>()))
            .Do(call => calls.Add("up " + call.ArgAt<string>(2)));

        await CreateSut().UpdateAsync(
            new UpdateStackCommand("orch-prod-demo", null, null, null, "test"), progress: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(["rename orch-test-demo", "up test"], calls);
    }

    [Fact]
    public async Task Cloning_GivesTheCloneTheSourcesValues()
    {
        var values = new Dictionary<string, string> { ["A"] = "1" };
        _values.GetCurrentAsync(_stack, Arg.Any<CancellationToken>()).Returns(values);
        _stacks.GetAsync("orch-test-demo", Arg.Any<CancellationToken>()).Returns((Stack?)null, _stack);

        await CreateSut().CloneAsync(new CloneStackCommand("orch-prod-demo", null, "test"), TestContext.Current.CancellationToken);

        await _values.Received(1).RecordAsync(
            Arg.Is<Stack>(s => s.DockerProjectName == "orch-test-demo"), StackRevisionReason.Cloned, values,
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    private StackDeploymentService CreateSut() => new(
        _stacks,
        Substitute.For<IAppRegistryRepository>(),
        _docker,
        Substitute.For<IAppRegistryClient>(),
        _files,
        _compose,
        Substitute.For<IStackBackupService>(),
        _values,
        _renamer,
        Substitute.For<ILogger<StackDeploymentService>>());
}
