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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Microsoft.AspNetCore.DataProtection;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Stacks;

public class StackValuesServiceTests
{
    private readonly IStackRepository _stacks = Substitute.For<IStackRepository>();
    private readonly IStackRevisionRepository _revisions = Substitute.For<IStackRevisionRepository>();
    private readonly IFileService _files = Substitute.For<IFileService>();
    private readonly ICurrentActor _actor = Substitute.For<ICurrentActor>();

    private readonly RegistryStack _stack = new()
    {
        Id = Guid.NewGuid(),
        StackName = "demo",
        DockerProjectName = "orch-demo",
        PackageId = "pkg",
        PackageVersion = "1.0.0"
    };

    public StackValuesServiceTests()
    {
        _files.GetInternalWorkspacePath("orch-demo").Returns("/ws");
        _revisions.AddAsync(Arg.Any<StackRevision>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<StackRevision>());
    }

    [Fact]
    public async Task RecordAsync_StoresChecksumAndPackageVersion_WithTheConfiguredRetention()
    {
        _files.GetComposeChecksumAsync("/ws", Arg.Any<CancellationToken>()).Returns("abc");
        _actor.Name.Returns("alice");

        await CreateSut(retention: 7).RecordAsync(
            _stack, StackRevisionReason.Updated, new Dictionary<string, string> { ["A"] = "1" }, "2.0.0",
            TestContext.Current.CancellationToken);

        await _revisions.Received(1).AddAsync(
            Arg.Is<StackRevision>(r =>
                r.StackId == _stack.Id && r.ComposeChecksum == "abc" && r.PackageVersion == "2.0.0" &&
                r.Reason == StackRevisionReason.Updated && r.Values["A"] == "1" && r.CreatedBy == "alice"),
            7,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordAsync_WithoutVersion_TakesTheStacksVersion()
    {
        await CreateSut().RecordAsync(
            _stack, StackRevisionReason.ValuesChanged, new Dictionary<string, string>(),
            ct: TestContext.Current.CancellationToken);

        await _revisions.Received(1).AddAsync(
            Arg.Is<StackRevision>(r => r.PackageVersion == "1.0.0"), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetCurrentAsync_ForAnUnmanagedProject_IsEmpty()
    {
        _stacks.GetAsync("external", Arg.Any<CancellationToken>()).Returns((Stack?)null);

        var values = await CreateSut().GetCurrentAsync("external", TestContext.Current.CancellationToken);

        Assert.Empty(values);
    }

    [Fact]
    public async Task GetCurrentAsync_ReturnsACopy_SoCallersCannotChangeTheStoredRevision()
    {
        var stored = new StackRevision { Values = new Dictionary<string, string> { ["A"] = "1" } };
        _revisions.GetLatestAsync(_stack.Id, Arg.Any<CancellationToken>()).Returns(stored);

        var values = await CreateSut().GetCurrentAsync(_stack, TestContext.Current.CancellationToken);
        values["A"] = "changed";

        Assert.Equal("1", stored.Values["A"]);
    }

    [Theory]
    [InlineData("abc", "abc", false)]
    [InlineData("abc", "def", true)]
    [InlineData(null, "def", false)]
    public async Task IsComposeModifiedAsync_ComparesWithTheNewestRevision(
        string? recorded, string current, bool expected)
    {
        _revisions.GetLatestAsync(_stack.Id, Arg.Any<CancellationToken>())
            .Returns(new StackRevision { ComposeChecksum = recorded });
        _files.GetComposeChecksumAsync("/ws", Arg.Any<CancellationToken>()).Returns(current);

        Assert.Equal(expected, await CreateSut().IsComposeModifiedAsync(_stack, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordAsync_StoresSchemaSecretsEncrypted_AndKeepsAStoredSecretThatWasLeftOut()
    {
        _files.ReadEnvSchemaAsync("/ws", Arg.Any<CancellationToken>()).Returns(
        [
            new EnvSchemaField("DB_PASSWORD", "password", true, null),
            new EnvSchemaField("API_KEY", "password", false, null),
            new EnvSchemaField("HOST", "text", true, null)
        ]);
        _revisions.GetLatestAsync(_stack.Id, Arg.Any<CancellationToken>()).Returns(new StackRevision
        {
            Secrets = new Dictionary<string, string> { ["API_KEY"] = _protector.Protect("kept") }
        });

        var recorded = await CreateSut().RecordAsync(
            _stack, StackRevisionReason.ValuesChanged,
            new Dictionary<string, string> { ["DB_PASSWORD"] = "pw", ["HOST"] = "db" },
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(new Dictionary<string, string> { ["HOST"] = "db" }, recorded.Values);
        Assert.NotEqual("pw", recorded.Secrets["DB_PASSWORD"]);
        Assert.Equal("pw", _protector.Unprotect(recorded.Secrets["DB_PASSWORD"]));
        Assert.Equal("kept", _protector.Unprotect(recorded.Secrets["API_KEY"]));
    }

    [Fact]
    public async Task RecordAsync_AnEmptySecret_ClearsIt()
    {
        _files.ReadEnvSchemaAsync("/ws", Arg.Any<CancellationToken>())
            .Returns([new EnvSchemaField("API_KEY", "password", false, null)]);
        _revisions.GetLatestAsync(_stack.Id, Arg.Any<CancellationToken>()).Returns(new StackRevision
        {
            Secrets = new Dictionary<string, string> { ["API_KEY"] = _protector.Protect("old") }
        });

        var recorded = await CreateSut().RecordAsync(
            _stack, StackRevisionReason.ValuesChanged, new Dictionary<string, string> { ["API_KEY"] = "" },
            ct: TestContext.Current.CancellationToken);

        Assert.Empty(recorded.Secrets);
        Assert.Empty(recorded.Values);
    }

    [Fact]
    public async Task RecordAsync_GeneratesAnEmptyGeneratedSecret_Encrypted()
    {
        _files.ReadEnvSchemaAsync("/ws", Arg.Any<CancellationToken>())
            .Returns([new EnvSchemaField("JWT_KEY", "text", true, null, Secret: true, Generate: new GenerateSpec(24, "hex"))]);

        var recorded = await CreateSut().RecordAsync(
            _stack, StackRevisionReason.Installed, new Dictionary<string, string> { ["JWT_KEY"] = "" },
            ct: TestContext.Current.CancellationToken);

        Assert.Empty(recorded.Values);
        Assert.Matches("^[0-9a-f]{24}$", _protector.Unprotect(recorded.Secrets["JWT_KEY"]));
    }

    [Fact]
    public async Task RecordAsync_KeepsAGeneratedValue_InsteadOfCreatingANewOne()
    {
        _files.ReadEnvSchemaAsync("/ws", Arg.Any<CancellationToken>()).Returns(
        [
            new EnvSchemaField("JWT_KEY", "text", true, null, Secret: true, Generate: GenerateSpec.Default),
            new EnvSchemaField("INSTANCE_ID", "text", true, null, Generate: GenerateSpec.Default)
        ]);
        var stored = _protector.Protect("generated-before");
        _revisions.GetLatestAsync(_stack.Id, Arg.Any<CancellationToken>()).Returns(new StackRevision
        {
            Values = new Dictionary<string, string> { ["INSTANCE_ID"] = "id-before" },
            Secrets = new Dictionary<string, string> { ["JWT_KEY"] = stored }
        });

        var recorded = await CreateSut().RecordAsync(
            _stack, StackRevisionReason.ValuesChanged, new Dictionary<string, string> { ["JWT_KEY"] = "" },
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(stored, recorded.Secrets["JWT_KEY"]);
        Assert.Equal("id-before", recorded.Values["INSTANCE_ID"]);
    }

    [Fact]
    public async Task RecordAsync_StoresASchemaV2SecretEncrypted()
    {
        _files.ReadEnvSchemaAsync("/ws", Arg.Any<CancellationToken>())
            .Returns([new EnvSchemaField("API_KEY", "text", true, null, Secret: true)]);

        var recorded = await CreateSut().RecordAsync(
            _stack, StackRevisionReason.ValuesChanged, new Dictionary<string, string> { ["API_KEY"] = "k" },
            ct: TestContext.Current.CancellationToken);

        Assert.Empty(recorded.Values);
        Assert.Equal("k", _protector.Unprotect(recorded.Secrets["API_KEY"]));
    }

    [Fact]
    public async Task GetCurrentAsync_DecryptsSecrets_GetViewAsync_OnlyNamesThem()
    {
        var revision = new StackRevision
        {
            Values = new Dictionary<string, string> { ["HOST"] = "db" },
            Secrets = new Dictionary<string, string> { ["DB_PASSWORD"] = _protector.Protect("pw") }
        };
        _revisions.GetLatestAsync(_stack.Id, Arg.Any<CancellationToken>()).Returns(revision);
        var sut = CreateSut();

        var current = await sut.GetCurrentAsync(_stack, TestContext.Current.CancellationToken);
        var view = await sut.GetViewAsync(_stack, TestContext.Current.CancellationToken);

        Assert.Equal("pw", current["DB_PASSWORD"]);
        Assert.False(view.Values.ContainsKey("DB_PASSWORD"));
        Assert.Equal(["DB_PASSWORD"], view.SecretsSet);
    }

    private readonly ValueProtector _protector = new(new EphemeralDataProtectionProvider());

    private StackValuesService CreateSut(int retention = 20) => new(
        _stacks, _revisions, _files, _protector, _actor, Options.Create(new OrchestratorOptions { RevisionRetention = retention }));
}
