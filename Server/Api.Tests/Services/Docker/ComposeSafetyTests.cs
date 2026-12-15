// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services.Docker;
using Microsoft.Extensions.Logging.Abstractions;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Docker;

public class ComposeSafetyTests
{
    private const string Postgres14 = """
        services:
          db:
            image: postgres:14
            volumes:
              - ./data:/var/lib/postgresql/data
          api:
            image: registry.example/api:1.0.0
        """;

    [Fact]
    public void ADatabaseWithANewMajorVersion_AndAVolume_IsWarnedAbout()
    {
        var next = Postgres14.Replace("postgres:14", "postgres:18-alpine").Replace("api:1.0.0", "api:2.0.0");

        var warning = Assert.Single(ComposeImageChanges.MajorVersionChangesWithData(Postgres14, next));

        // The api changes its major too, but keeps no data.
        Assert.Contains("'db'", warning);
        Assert.Contains("postgres:18-alpine", warning);
    }

    [Theory]
    [InlineData("postgres:14.12")]
    [InlineData("${DB_IMAGE}")]
    [InlineData("mariadb:18")]
    public void AMinorUpdate_AVariableImage_OrAnotherImage_IsNotWarnedAbout(string image)
        => Assert.Empty(ComposeImageChanges.MajorVersionChangesWithData(Postgres14, Postgres14.Replace("postgres:14", image)));

    [Fact]
    public void AFirstDeploy_HasNothingToCompare()
        => Assert.Empty(ComposeImageChanges.MajorVersionChangesWithData("", Postgres14));

    [Theory]
    [InlineData("24.0.7", true)]
    [InlineData("25.0.0", false)]
    [InlineData("29.0.1", false)]
    public void ADockerEngineBelow25_IsASystemWarning(string version, bool warned)
    {
        var warnings = new SystemWarnings();

        DockerEngineCheck.Evaluate(version, warnings, NullLogger.Instance);

        Assert.Equal(warned, warnings.All().Count == 1);
    }
}
