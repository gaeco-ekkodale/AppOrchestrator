// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using Gaeco.AppOrchestrator.Abstractions.Environments;
using Gaeco.AppOrchestrator.Abstractions.Lifecycle;
using Gaeco.AppOrchestrator.Api.Tests.Services.Http;
using Gaeco.AppOrchestrator.Module.Platform;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Platform;

/// <summary>Finding the platform host, calling it with its key, and switching the registration on.</summary>
public class PlatformHostAccessTests
{
    private static readonly PlatformHostEndpoint Host = new("http://platformconfig:80", "the-key");

    [Fact]
    public async Task EveryCall_CarriesTheKeyOfTheHostsLabel()
    {
        var handler = new RecordingHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)));

        using var response = await Client(handler, new EnvironmentNotices())
            .SendAsync(HttpMethod.Post, Host, "dev", "/api/apps/usecase/secrets/rotate", null, TestContext.Current.CancellationToken);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("http://platformconfig/api/apps/usecase/secrets/rotate", request.RequestUri!.ToString());
        Assert.Equal(["the-key"], request.Headers.GetValues(PlatformHost.KeyHeader));
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public async Task AHostWithoutKey_IsNotCalled_AndANoticeOfTheEnvironment()
    {
        var handler = new RecordingHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var notices = new EnvironmentNotices();

        var ex = await Assert.ThrowsAsync<PlatformHostKeyException>(() => Client(handler, notices)
            .SendAsync(HttpMethod.Post, Host with { Key = null }, "dev", "/api/snapshot", null, TestContext.Current.CancellationToken));

        Assert.Contains("orchestrator.platform.key", ex.Message);
        Assert.Empty(handler.Requests);
        Assert.Equal("platform-key", Assert.Single(notices.For("dev")).Source);
    }

    [Fact]
    public async Task ARefusedKey_IsANoticeOfTheEnvironment_UntilTheHostAcceptsItAgain()
    {
        var refuse = true;
        var handler = new RecordingHttpMessageHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(refuse ? HttpStatusCode.Unauthorized : HttpStatusCode.OK)));
        var notices = new EnvironmentNotices();
        var client = Client(handler, notices);

        var ex = await Assert.ThrowsAsync<PlatformHostKeyException>(() =>
            client.SendAsync(HttpMethod.Delete, Host, "dev", "/api/apps/usecase", null, TestContext.Current.CancellationToken));
        Assert.Contains("401", ex.Message);
        Assert.Equal("platform-key", Assert.Single(notices.For("dev")).Source);

        refuse = false;
        using var response = await client.SendAsync(HttpMethod.Delete, Host, "dev", "/api/apps/usecase", null, TestContext.Current.CancellationToken);
        Assert.Empty(notices.For("dev"));
    }

    [Fact]
    public void TheHost_IsTheOneContainerWithTheHostLabel_InTheEnvironmentsNetwork_WithTheKeyOfItsLabel()
    {
        var (host, error) = PlatformHost.Resolve(
        [
            Container("pluginhost", "prod", hostLabel: true, port: 8080, key: "prod-key"),
            Container("pluginhost-other", "staging", hostLabel: true, port: 8080, key: "staging-key"),
            Container("usecase", "prod", hostLabel: false, port: 80)
        ], "prod");

        Assert.Equal(new PlatformHostEndpoint("http://pluginhost:8080", "prod-key"), host);
        Assert.Null(error);

        var (withoutKey, _) = PlatformHost.Resolve([Container("pluginhost", "prod", hostLabel: true, port: 8080, key: " ")], "prod");
        Assert.Null(withoutKey!.Key);

        var (none, why) = PlatformHost.Resolve([Container("usecase", "prod", hostLabel: false, port: 80)], "prod");
        Assert.Null(none);
        Assert.Contains("orchestrator.platform=true", why);
    }

    [Fact]
    public void TheRegistration_IsOffByDefault_AndRegistersNothing()
    {
        using var provider = Build();

        Assert.Empty(provider.GetServices<IStackLifecycleHook>());
        Assert.Null(provider.GetService<IPlatformHostClient>());
    }

    [Fact]
    public void Enabled_TheRegistrationHookIsTheOnlyThingItAdds_AndItsDependenciesResolve()
    {
        var services = HostServices();
        services.AddPlatformRegistrationModule(Configuration(("Modules:PlatformRegistration:Enabled", "true")));

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.Equal("platform-registration", Assert.Single(provider.GetServices<IStackLifecycleHook>()).Name);
        Assert.Empty(provider.GetServices<IEnvironmentLifecycleHook>());
    }

    private static PlatformHostClient Client(HttpMessageHandler handler, IEnvironmentNotices notices)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler, disposeHandler: false));
        return new PlatformHostClient(factory, notices);
    }

    private static ContainerListResponse Container(string name, string network, bool hostLabel, ushort port, string? key = null)
    {
        var labels = new Dictionary<string, string>();
        if (hostLabel)
            labels[PlatformHost.HostLabel] = "true";
        if (key is not null)
            labels[PlatformHost.KeyLabel] = key;

        return new()
        {
            ID = name,
            Names = ["/" + name],
            Labels = labels,
            Ports = [new Port { Type = "tcp", PrivatePort = port }],
            NetworkSettings = new SummaryNetworkSettings { Networks = new Dictionary<string, EndpointSettings> { [network] = new() } }
        };
    }

    private static ServiceProvider Build(params (string Key, string Value)[] settings)
    {
        var services = HostServices();
        services.AddPlatformRegistrationModule(Configuration(settings));
        return services.BuildServiceProvider();
    }

    private static ServiceCollection HostServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Substitute.For<IDockerClient>());
        return services;
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value))
            .Build();
}
