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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Microsoft.AspNetCore.DataProtection;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Docker;

public class ComposeEnvironmentBuilderTests
{
    private readonly INetworkRepository _networks = Substitute.For<INetworkRepository>();
    private readonly IFileService _files = Substitute.For<IFileService>();
    private readonly IStackValuesService _values = Substitute.For<IStackValuesService>();

    public ComposeEnvironmentBuilderTests()
    {
        _files.GetHostWorkspacePath("orch-demo", Arg.Any<CancellationToken>()).Returns("/host/stacks/orch-demo");
        _networks.GetByNameAsync("prod", Arg.Any<CancellationToken>()).Returns(new Network
        {
            Name = "prod",
            EnvironmentVariables = [new EnvironmentVariable { Name = "DB_HOST", Value = "shared-db" }]
        });
    }

    [Fact]
    public async Task BuildAsync_HandsTheStacksValuesToCompose()
    {
        _values.GetCurrentAsync("orch-demo", Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["API_KEY"] = "secret" });

        var env = await CreateSut().BuildAsync("orch-demo", "prod", TestContext.Current.CancellationToken);

        Assert.Equal("secret", env["API_KEY"]);
        Assert.Equal("/host/stacks/orch-demo/volumes", env[IComposeEnvironmentBuilder.Keys.VolumeBasePath]);
    }

    [Fact]
    public async Task BuildAsync_SharedAndSystemValuesWin_OverAStackValueOfTheSameName()
    {
        // Same precedence as with the former .env file: the process environment came first.
        _values.GetCurrentAsync("orch-demo", Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string>
            {
                ["DB_HOST"] = "own-db",
                [IComposeEnvironmentBuilder.Keys.StackName] = "spoofed"
            });

        var env = await CreateSut().BuildAsync("orch-demo", "prod", TestContext.Current.CancellationToken);

        Assert.Equal("shared-db", env["DB_HOST"]);
        Assert.Equal("orch-demo", env[IComposeEnvironmentBuilder.Keys.StackName]);
    }

    [Fact]
    public async Task BuildAsync_FillsWhatTheStackLeavesUnset_WithTheSchemasDefault()
    {
        _files.GetInternalWorkspacePath("orch-demo").Returns("/orchestrator/stacks/orch-demo");
        _files.ReadEnvSchemaAsync("/orchestrator/stacks/orch-demo", Arg.Any<CancellationToken>()).Returns(
        [
            new EnvSchemaField("LOG_LEVEL", "text", true, "info"),
            new EnvSchemaField("PORT", "text", false, "8080"),
            new EnvSchemaField("TIMEOUT", "text", false, "30"),
            new EnvSchemaField("DB_HOST", "text", true, "schema-db")
        ]);
        _values.GetCurrentAsync("orch-demo", Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["PORT"] = "9000", ["TIMEOUT"] = "" });

        var env = await CreateSut().BuildAsync("orch-demo", "prod", TestContext.Current.CancellationToken);

        Assert.Equal("info", env["LOG_LEVEL"]);
        Assert.Equal("9000", env["PORT"]);
        Assert.Equal("30", env["TIMEOUT"]);
        Assert.Equal("shared-db", env["DB_HOST"]);
    }

    [Fact]
    public async Task BuildAsync_DecryptsASecretSharedVariable()
    {
        _networks.GetByNameAsync("prod", Arg.Any<CancellationToken>()).Returns(new Network
        {
            Name = "prod",
            EnvironmentVariables = [new EnvironmentVariable { Name = "DB_PASSWORD", Value = _protector.Protect("s3cret"), IsSecret = true }]
        });
        _values.GetCurrentAsync("orch-demo", Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());

        var env = await CreateSut().BuildAsync("orch-demo", "prod", TestContext.Current.CancellationToken);

        Assert.Equal("s3cret", env["DB_PASSWORD"]);
    }

    private readonly ValueProtector _protector = new(new EphemeralDataProtectionProvider());

    private ComposeEnvironmentBuilder CreateSut() => new(
        Options.Create(new OrchestratorOptions { DockerHostUri = "unix:///var/run/docker.sock" }),
        _networks, _files, _values, _protector);
}
