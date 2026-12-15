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
using Gaeco.AppOrchestrator.Api.Services.Stacks;
using Gaeco.AppOrchestrator.Api.Shared.Utils;

namespace Gaeco.AppOrchestrator.Api.Tests.Shared.Utils;

public class EnvValueCheckTests
{
    private const string Schema = """
        envSchema:
          - name: APP_HOSTNAME
            label: Public hostname
            type: hostname
          - name: APP_TELEMETRY_ENDPOINT
            type: url
          - name: APP_DB_USER
            type: text
            minLength: 2
            maxLength: 8
            pattern: "^[a-z_][a-z0-9_]*$"
            patternMessage: Lower-case letters, digits and _ only
          - name: APP_WORKER_COUNT
            type: number
            default: 4
            min: 1
            max: 64
          - name: APP_LOG_LEVEL
            type: select
            options:
              - value: Warning
                label: Warnings only
              - Information
          - name: APP_SMTP_ENABLED
            type: boolean
            default: False
          - name: APP_DB_PASSWORD
            type: text
            secret: true
            pattern: "[a-z]+"
            generate: true
        """;

    private static EnvSchemaField Field(string name) => EnvSchema.Parse(Schema).Single(f => f.Name == name);

    [Fact]
    public void Parse_ReadsOptionsBoundsAndPattern()
    {
        var fields = EnvSchema.Parse(Schema);

        var select = fields.Single(f => f.Name == "APP_LOG_LEVEL");
        Assert.Equal([new EnvOption("Warning", "Warnings only"), new EnvOption("Information", "Information")], select.Options);

        var number = fields.Single(f => f.Name == "APP_WORKER_COUNT");
        Assert.Equal((1m, 64m, "4"), (number.Min, number.Max, number.DefaultValue));

        var text = fields.Single(f => f.Name == "APP_DB_USER");
        Assert.Equal((2, 8, "^[a-z_][a-z0-9_]*$", "Lower-case letters, digits and _ only"),
            (text.MinLength, text.MaxLength, text.Pattern, text.PatternMessage));

        Assert.Equal("false", fields.Single(f => f.Name == "APP_SMTP_ENABLED").DefaultValue);
    }

    [Theory]
    [InlineData("APP_HOSTNAME", "app.example.com", null)]
    [InlineData("APP_HOSTNAME", "app_example", "is not a valid hostname")]
    [InlineData("APP_TELEMETRY_ENDPOINT", "https://otel.example.com:4317", null)]
    [InlineData("APP_TELEMETRY_ENDPOINT", "otel:4317/v1", "is not an absolute URL")]
    [InlineData("APP_DB_USER", "app", null)]
    [InlineData("APP_DB_USER", "a", "must be at least 2 characters long")]
    [InlineData("APP_DB_USER", "application", "must be at most 8 characters long")]
    [InlineData("APP_DB_USER", "App", "Lower-case letters, digits and _ only")]
    [InlineData("APP_WORKER_COUNT", "1.5", null)]
    [InlineData("APP_WORKER_COUNT", "four", "is not a number")]
    [InlineData("APP_WORKER_COUNT", "0", "must be at least 1")]
    [InlineData("APP_WORKER_COUNT", "65", "must be at most 64")]
    [InlineData("APP_LOG_LEVEL", "Warning", null)]
    [InlineData("APP_LOG_LEVEL", "Warnings only", "must be one of: Warning, Information")]
    [InlineData("APP_SMTP_ENABLED", "true", null)]
    [InlineData("APP_SMTP_ENABLED", "yes", "must be true or false")]
    public void Check_AppliesTheRulesOfTheType(string name, string value, string? expected)
        => Assert.Equal(expected, EnvValueCheck.Check(Field(name), value));

    [Fact]
    public void Invalid_SkipsEmptyValues_AndAGeneratedValueTheStackKeeps()
    {
        var schema = EnvSchema.Parse(Schema);
        var values = new Dictionary<string, string>
        {
            ["APP_HOSTNAME"] = "",
            ["APP_WORKER_COUNT"] = "0",
            ["APP_DB_PASSWORD"] = "GENERATED123"
        };

        var kept = ValuesCompletenessCheck.Invalid(schema, values, stored: values);
        var entered = ValuesCompletenessCheck.Invalid(schema, values);

        Assert.Equal([new InvalidValue("APP_WORKER_COUNT", "must be at least 1")], kept);
        Assert.Equal(["APP_WORKER_COUNT", "APP_DB_PASSWORD"], entered.Select(i => i.Name));
    }

    [Fact]
    public void Describe_NamesMissingAndInvalidValues_WithoutTheValue()
    {
        var message = MissingValues.Describe("shop",
            new ValuesCheckResult(["DB_HOST"], [new InvalidValue("DB_PASSWORD", "must be at least 12 characters long")]));

        Assert.Equal(
            "'shop' is missing required values: DB_HOST. 'shop' has invalid values: DB_PASSWORD: must be at least 12 characters long.",
            message);
    }
}
