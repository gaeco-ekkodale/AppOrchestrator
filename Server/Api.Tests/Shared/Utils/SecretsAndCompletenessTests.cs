// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services;
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Microsoft.AspNetCore.DataProtection;

namespace Gaeco.AppOrchestrator.Api.Tests.Shared.Utils;

public class SecretsAndCompletenessTests
{
    private readonly ValueProtector _protector = new(new EphemeralDataProtectionProvider());

    [Fact]
    public void EnvSchema_ReadsTheFieldsPackagesShip()
    {
        // Same shape as the gaeco packages: "default", not "defaultValue".
        const string yaml = """
            envSchema:
              - name: IMAGE_BASE_PATH
                label: Image Registry Base Path
                type: text
                required: true
                default: ghcr.io/gaeco
              - name: DB_PASSWORD
                type: password
                required: true
              - name: OPTIONAL
                type: text
            """;

        var fields = EnvSchema.Parse(yaml);

        Assert.Equal(["IMAGE_BASE_PATH", "DB_PASSWORD", "OPTIONAL"], fields.Select(f => f.Name));
        Assert.Equal("ghcr.io/gaeco", fields[0].DefaultValue);
        Assert.True(fields[1].IsSecret);
        Assert.False(fields[2].Required);
    }

    [Fact]
    public void EnvSchema_ReadsSchemaV2_SecretGenerateGroupsAndSelect()
    {
        const string yaml = """
            groups:
              - id: database
                label: Database
                advanced: true
            envSchema:
              - name: DB_PASSWORD
                label: Database password
                secret: true
                required: true
                generate:
                  length: 48
                  charset: hex
                group: database
              - name: JWT_KEY
                label: JWT key
                secret: true
                generate: true
              - name: LOG_LEVEL
                label: Log level
                type: select
                default: info
                advanced: true
                options:
                  - debug
                  - value: info
                    label: Info
            """;

        var fields = EnvSchema.Parse(yaml);

        Assert.Equal(["DB_PASSWORD", "JWT_KEY", "LOG_LEVEL"], fields.Select(f => f.Name));
        Assert.True(fields[0].IsSecret);
        Assert.Equal(new GenerateSpec(48, "hex"), fields[0].Generate);
        Assert.Equal(GenerateSpec.Default, fields[1].Generate);
        Assert.False(fields[2].IsSecret);
        Assert.Null(fields[2].Generate);
        Assert.Equal("info", fields[2].DefaultValue);
    }

    [Theory]
    [InlineData("alphanumeric", "^[A-Za-z0-9]{40}$")]
    [InlineData("hex", "^[0-9a-f]{40}$")]
    [InlineData("base64url", "^[A-Za-z0-9_-]{40}$")]
    public void GenerateSpec_CreatesAValueOfTheLengthAndCharset(string charset, string pattern)
    {
        var spec = new GenerateSpec(40, charset);

        Assert.Matches(pattern, spec.Create());
        Assert.NotEqual(spec.Create(), spec.Create());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not: [valid")]
    public void EnvSchema_WithoutUsableContent_HasNoFields(string yaml)
        => Assert.Empty(EnvSchema.Parse(yaml));

    [Fact]
    public void Missing_CountsStackValues_SharedVariablesAndDefaults()
    {
        IReadOnlyList<EnvSchemaField> schema =
        [
            new("FROM_STACK", "text", true, null),
            new("FROM_ENVIRONMENT", "text", true, null),
            new("WITH_DEFAULT", "text", true, "x"),
            new("OPTIONAL", "text", false, null),
            new("NOWHERE", "password", true, null),
            new("GENERATED", "text", true, null, Secret: true, Generate: GenerateSpec.Default)
        ];

        var missing = ValuesCompletenessCheck.Missing(schema, ["FROM_STACK"], ["FROM_ENVIRONMENT"]);

        Assert.Equal(["NOWHERE"], missing);
    }

    [Fact]
    public void SharedVariables_ProtectsASecret_AndNeverMistakesTheNewCiphertextForAChange()
    {
        var (first, _) = SharedVariables.Apply([], [new SharedVariableInput("DB_PASSWORD", "pw", true)], _protector);
        Assert.NotEqual("pw", first[0].Value);

        // Saved again with the same plain value: a fresh ciphertext, but no change.
        var (_, changedSame) = SharedVariables.Apply(first, [new SharedVariableInput("DB_PASSWORD", "pw", true)], _protector);
        var (_, changedOther) = SharedVariables.Apply(first, [new SharedVariableInput("DB_PASSWORD", "other", true)], _protector);

        Assert.False(changedSame);
        Assert.True(changedOther);
    }

    [Fact]
    public void SharedVariables_ASecretSentWithoutValue_KeepsTheStoredOne()
    {
        var (stored, _) = SharedVariables.Apply([], [new SharedVariableInput("DB_PASSWORD", "pw", true)], _protector);

        var (kept, changed) = SharedVariables.Apply(stored, [new SharedVariableInput("DB_PASSWORD", null, true)], _protector);

        Assert.False(changed);
        Assert.Equal("pw", SharedVariables.Resolve(new Network { Name = "n", EnvironmentVariables = kept }, _protector)["DB_PASSWORD"]);
    }

    [Fact]
    public void SharedVariables_ANewSecretWithoutValue_IsRefused()
        => Assert.Throws<ArgumentException>(() =>
            SharedVariables.Apply([], [new SharedVariableInput("DB_PASSWORD", null, true)], _protector));
}
