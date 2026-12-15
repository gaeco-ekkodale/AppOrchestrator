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
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

/// <summary>An update of a stack with a stored secret, as the stack page sends it.</summary>
public class ValuesCompletenessCheckTests
{
    private readonly IFileService _files = Substitute.For<IFileService>();
    private readonly IStackValuesService _values = Substitute.For<IStackValuesService>();
    private readonly CustomStack _stack = new() { StackName = "esg", DockerProjectName = "orch-prod-esg", NetworkName = "prod" };

    public ValuesCompletenessCheckTests()
    {
        _files.GetInternalWorkspacePath(_stack.DockerProjectName).Returns("/ws");
        _files.ReadEnvSchemaAsync("/ws", Arg.Any<CancellationToken>()).Returns(
        [
            new EnvSchemaField("DB_HOST", "text", true, null),
            new EnvSchemaField("DB_PASSWORD", "text", true, null, Secret: true)
        ]);
        _values.GetViewAsync(_stack, Arg.Any<CancellationToken>())
            .Returns(new StackValuesView(new Dictionary<string, string> { ["DB_HOST"] = "db" }, ["DB_PASSWORD"]));
    }

    [Fact]
    public async Task AnUpdateWithoutTheSecret_KeepsIt_AndIsComplete()
    {
        var result = await Sut().CheckAsync(
            _stack, version: null, new Dictionary<string, string> { ["DB_HOST"] = "db2" }, "prod",
            TestContext.Current.CancellationToken);

        Assert.False(result.HasProblems);
    }

    [Fact]
    public async Task AnUpdateThatSendsTheSecretEmpty_ClearsIt_AndIsIncomplete()
    {
        // Why the stack page leaves an untouched secret out instead of sending it empty.
        var result = await Sut().CheckAsync(
            _stack, version: null, new Dictionary<string, string> { ["DB_HOST"] = "db2", ["DB_PASSWORD"] = "" }, "prod",
            TestContext.Current.CancellationToken);

        Assert.Equal(["DB_PASSWORD"], result.Missing);
    }

    private ValuesCompletenessCheck Sut() => new(
        Substitute.For<IAppRegistryClient>(),
        Substitute.For<IAppRegistryRepository>(),
        Substitute.For<INetworkRepository>(),
        _files,
        _values);
}
