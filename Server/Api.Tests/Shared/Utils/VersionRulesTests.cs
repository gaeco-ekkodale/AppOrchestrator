// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Endpoints.Stacks;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Shared.Utils;

/// <summary>The rules an environment sets for versions, as one table.</summary>
public class VersionRulesTests
{
    [Theory]
    [InlineData("postgres:18", true)]
    [InlineData("ghcr.io/gaeco/access-server:1.0.77", true)]
    [InlineData("registry.local:5000/app:2.1.0", true)]
    [InlineData("app@sha256:abc", true)]
    [InlineData("postgres", false)]
    [InlineData("registry.local:5000/app", false)]
    [InlineData("app:latest", false)]
    [InlineData("app:latest-dev", false)]
    [InlineData("${IMAGE_BASE_PATH}/app:${APP_TAG}", false)]
    public void FixedImageTags(string image, bool isFixed)
        => Assert.Equal(isFixed, VersionRules.HasFixedTag(image));

    [Theory]
    [InlineData("1.0.10", "1.0.9", 1)]
    [InlineData("1.0.9", "1.0.10", -1)]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("1.0.0-dev", "1.0.0", -1)]
    [InlineData("2.0", "1.9.9", 1)]
    [InlineData("v1.2.3", "1.2.3", 0)]
    [InlineData("0.9.5-dev.9", "0.9.5-dev.10", -1)]
    [InlineData("0.9.5-rc.1", "0.9.5-rc.2", -1)]
    [InlineData("0.9.5-dev.10", "0.9.5-rc.1", -1)]
    [InlineData("0.9.5-rc.2", "0.9.5", -1)]
    [InlineData("0.9.5-dev", "0.9.5-dev.1", -1)]
    [InlineData("1.0.0-1", "1.0.0-alpha", -1)]
    [InlineData("1.0.0-alpha.beta", "1.0.0-alpha.1", 1)]
    [InlineData("1.0.0-dev.3+abc", "1.0.0-dev.3+def", 0)]
    [InlineData("1.0.0+build-7", "1.0.0", 0)]
    public void SemanticOrder(string a, string b, int expected)
        => Assert.Equal(expected, Math.Sign(VersionRules.Compare(a, b)));

    [Theory]
    [InlineData("0.9.5-dev.3", "dev", true)]
    [InlineData("0.9.5-dev", "dev", true)]
    [InlineData("0.9.5-rc.2", "dev", false)]
    [InlineData("0.9.5-devel.1", "dev", false)]
    [InlineData("0.9.5", "dev", false)]
    [InlineData("0.9.5", "", true)]
    [InlineData("0.9.5+build.1", "", true)]
    [InlineData("0.9.5-rc.2", "", false)]
    [InlineData("1.2.0-staging", "staging", true)]
    [InlineData("1.2.0-staging.4", "staging", true)]
    [InlineData("1.2.0-staging", "-staging", true)]
    [InlineData("1.2.0-staging.4", "-staging", true)]
    [InlineData("1.2.0-STAGING.4", "staging", true)]
    [InlineData("1.2.0-customer-acme.2", "customer-acme", true)]
    [InlineData("0.9.5-rc.1", "rc.1", true)]
    [InlineData("0.9.5-rc.2", "rc.1", false)]
    public void VersionCheck_MatchesTheChannel(string version, string suffix, bool allowed)
        => Assert.Equal(allowed, VersionCheck.IsVersionAllowed(version, [new AllowedVersionSuffix { Suffix = suffix }]));

    [Fact]
    public void VersionCheck_NamesTheChannelsItRefuses()
    {
        var network = new Network
        {
            Name = "test",
            AllowedVersionSuffixes = [new AllowedVersionSuffix { Suffix = "" }, new AllowedVersionSuffix { Suffix = "-rc" }],
        };

        Assert.Null(VersionCheck.DescribeViolation(network, "0.9.5-rc.2", network.Name));
        Assert.Contains("(stable), -rc.", VersionCheck.DescribeViolation(network, "0.9.5-dev.3", network.Name));
    }

    [Fact]
    public void AnOpenEnvironment_AcceptsEverything()
        => Assert.Null(VersionRules.Violation(new Network { Name = "dev" }, "0.9.0-dev", isPreRelease: true,
            "services: {app: {image: app:latest}}", currentVersion: "1.0.0"));

    [Fact]
    public void AStrictEnvironment_RefusesEachRule()
    {
        var strict = new Network { Name = "prod", AllowPreReleases = false, RequireFixedImageTags = true, AllowDowngrade = false };
        const string pinned = "services: {app: {image: app:1.2.0}}";

        Assert.Contains("pre-release", VersionRules.Violation(strict, "1.2.0", true, pinned, null));
        Assert.Contains("app: app:latest", VersionRules.Violation(strict, "1.2.0", false, "services: {app: {image: app:latest}}", null));
        Assert.Contains("older", VersionRules.Violation(strict, "1.1.0", false, pinned, "1.2.0"));
        Assert.Null(VersionRules.Violation(strict, "1.3.0", false, pinned, "1.2.0"));
        Assert.Contains("older", VersionRules.Violation(strict, "0.9.5-dev.9", false, pinned, "0.9.5-dev.10"));
        Assert.Null(VersionRules.Violation(strict, "0.9.5-dev.10", false, pinned, "0.9.5-dev.9"));
    }

    [Fact]
    public async Task AProtectedStack_CannotBeDeleted()
    {
        var stacks = Substitute.For<IStackRepository>();
        stacks.GetAsync("orch-prod-core", Arg.Any<CancellationToken>())
            .Returns(new CustomStack { StackName = "core", DockerProjectName = "orch-prod-core", IsProtected = true });
        var launcher = Substitute.For<IOperationLauncher>();
        var endpoint = Factory.Create<DeleteStack>(launcher, stacks);

        var refused = await Assert.ThrowsAsync<ValidationFailureException>(() =>
            endpoint.HandleAsync(new Gaeco.AppOrchestrator.Api.Shared.Routing.StackRouteParams { ProjectName = "orch-prod-core" },
                TestContext.Current.CancellationToken));

        Assert.Contains("protected", refused.Message);
        await launcher.DidNotReceiveWithAnyArgs().LaunchAsync(default, default!, default, default!, default);
    }
}
