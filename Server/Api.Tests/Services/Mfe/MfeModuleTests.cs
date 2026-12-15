// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Gaeco.AppOrchestrator.Module.Mfe;
using Docker.DotNet;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Mfe;

/// <summary>
/// What the module puts into the container, and what it leaves out.
///
/// The switch is the point: turning the module off has to mean nothing is registered, not that
/// a disabled service sits there checking a flag on every call.
/// </summary>
public class MfeModuleTests
{
    [Fact]
    public void ByDefault_TheHookTheListenerAndTheRetryAreRegistered()
    {
        using var provider = Build();

        Assert.Single(provider.GetServices<IStackLifecycleHook>());
        Assert.Equal(2, provider.GetServices<IHostedService>().Count());
    }

    [Fact]
    public void Disabled_RegistersNothingAtAll()
    {
        using var provider = Build(("Modules:Mfe:Enabled", "false"));

        Assert.Empty(provider.GetServices<IStackLifecycleHook>());
        Assert.Empty(provider.GetServices<IHostedService>());

        // Not even the options, so a misconfigured section cannot bite an installation that
        // has the module switched off.
        Assert.Null(provider.GetService<IMfeSyncService>());
    }

    [Fact]
    public void WithoutTheEventListener_TheAfterDeploySyncStillRuns()
    {
        // The two are separable on purpose: where the orchestrator is the only thing touching
        // Docker, watching the event stream earns nothing, but a deployment still has to reach
        // the host.
        using var provider = Build(
            ("Modules:Mfe:EventListenerEnabled", "false"), ("Modules:Mfe:PendingSyncRetrySeconds", "0"));

        Assert.Single(provider.GetServices<IStackLifecycleHook>());
        Assert.Empty(provider.GetServices<IHostedService>());
    }

    [Fact]
    public void TheHostItDependsOnIsTheOnlyThingItNeeds()
    {
        // Validating on build is what keeps the module's ambient dependencies honest: an
        // IDockerClient and the repositories come from the host, and nothing else may
        // quietly creep in.
        var services = HostServices();
        services.AddMfeModule(Configuration());

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.NotNull(provider.GetService<IStackLifecycleHook>());
    }

    private static ServiceProvider Build(params (string Key, string Value)[] settings)
    {
        var services = HostServices();
        services.AddMfeModule(Configuration(settings));
        return services.BuildServiceProvider();
    }

    /// <summary>What the module expects the host to have registered already.</summary>
    private static ServiceCollection HostServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Substitute.For<IDockerClient>());
        services.AddScoped(_ => Substitute.For<INetworkRepository>());
        services.AddScoped(_ => Substitute.For<IStackRepository>());
        return services;
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value))
            .Build();
}
