// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Abstractions.Environments;
using Gaeco.AppOrchestrator.Api.Tests.Services.Http;
using Gaeco.AppOrchestrator.Module.Mfe;
using Gaeco.AppOrchestrator.Module.Platform;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Net;
using System.Text.Json;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Mfe;

public class MfeSyncServiceTests
{
    [Fact]
    public async Task SyncNetworkAsync_PostsSnapshotDtoForTargetNetwork()
    {
        var handler = new RecordingHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        var clientFactory = Substitute.For<IHttpClientFactory>();
        clientFactory.CreateClient("MfeHostClient").Returns(new HttpClient(handler));

        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        // One host container and one plugin container in target network.
        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new()
                {
                    ID = "host-1",
                    State = "running",
                    Names = ["/mfe-host"],
                    Labels = new Dictionary<string, string>
                    {
                        [MfeLabels.HostEnabled] = "true",
                        [PlatformHost.KeyLabel] = "key-for-tests"
                    },
                    Ports = [new Port { Type = "tcp", PrivatePort = 8080 }],
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                },
                new()
                {
                    ID = "plugin-1",
                    State = "running",
                    Names = ["/todo-ui"],
                    Labels = new Dictionary<string, string>
                    {
                        ["com.docker.compose.project"] = "orch-todo",
                        ["app.client"] = "app-todo",
                        ["app.mfe.entrypointPath"] = "assets/remoteEntry.js",
                        ["app.mfe.displayName"] = "Todo",
                        ["app.mfe.exposedModule"] = "./Module",
                        ["app.mfe.route"] = "/todo",
                        ["app.mfe.customMeta"] = "v1"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                },
                new()
                {
                    ID = "viewer-1",
                    State = "running",
                    Names = ["/orch-todo-todo-viewer-1"],
                    Labels = new Dictionary<string, string>
                    {
                        ["com.docker.compose.project"] = "orch-todo",
                        ["app.client"] = "app-todo",
                        ["app.mfe.entrypointPath"] = "assets/remoteEntry.js",
                        ["app.mfe.exposedModule"] = "./Viewer",
                        ["app.mfe.viewer.title"] = "Todos"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                },
                new()
                {
                    ID = "plugin-2",
                    State = "exited",
                    Names = ["/other-ui"],
                    Labels = new Dictionary<string, string>
                    {
                        ["app.mfe.entrypointPath"] = "assets/remoteEntry.js",
                        ["app.mfe.displayName"] = "Other"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["other-network"] = new()
                        }
                    }
                }
            ]));

        var sut = new MfeSyncService(
            dockerClient,
            clientFactory,
            new EnvironmentNotices(),
            Options.Create(new MfeOptions { RetryDelaySeconds = 0 }),
            Substitute.For<ILogger<MfeSyncService>>());

        await sut.SyncNetworkAsync("my-network", CancellationToken.None);

        Assert.Single(handler.Requests);
        Assert.Equal("http://mfe-host:8080/api/snapshot", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal(["key-for-tests"], handler.Requests[0].Headers.GetValues(PlatformHost.KeyHeader));
        Assert.Null(handler.Requests[0].Headers.Authorization);

        var json = await handler.Requests[0].Content!.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(json);

        var plugins = doc.RootElement.GetProperty("plugins");
        Assert.Equal(2, plugins.GetArrayLength());

        // Without app.mfe.displayName the host names the MFE by its own labels, not by the container.
        var viewer = plugins[1];
        Assert.Equal("./Viewer", viewer.GetProperty("exposedModule").GetString());
        Assert.True(!viewer.TryGetProperty("displayName", out var viewerName) || viewerName.ValueKind == JsonValueKind.Null);

        var first = plugins[0];
        Assert.False(first.TryGetProperty("packageId", out _));
        Assert.Equal("app-todo", first.GetProperty("client").GetString());
        Assert.False(first.TryGetProperty("id", out _));
        Assert.Equal("Todo", first.GetProperty("displayName").GetString());
        Assert.Equal("http://todo-ui", first.GetProperty("containerBaseUrl").GetString());
        Assert.Equal("assets/remoteEntry.js", first.GetProperty("entrypointPath").GetString());
        Assert.Equal("./Module", first.GetProperty("exposedModule").GetString());
        Assert.Equal("/todo", first.GetProperty("route").GetString());
        Assert.Equal("running", first.GetProperty("state").GetString());
        Assert.False(first.TryGetProperty("labels", out _));
        Assert.False(first.TryGetProperty("app.mfe.customMeta", out _));
    }

    [Fact]
    public async Task SyncNetworkAsync_DoesNothing_WhenNoHostContainerExists()
    {
        var handler = new RecordingHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        var clientFactory = Substitute.For<IHttpClientFactory>();
        clientFactory.CreateClient("MfeHostClient").Returns(new HttpClient(handler));

        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);
        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new()
                {
                    ID = "plugin-1",
                    State = "running",
                    Names = ["/todo-ui"],
                    Labels = new Dictionary<string, string>
                    {
                        ["app.mfe.displayName"] = "Todo"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                }
            ]));

        var sut = new MfeSyncService(
            dockerClient,
            clientFactory,
            new EnvironmentNotices(),
            Options.Create(new MfeOptions { RetryDelaySeconds = 0 }),
            Substitute.For<ILogger<MfeSyncService>>());

        await sut.SyncNetworkAsync("my-network", CancellationToken.None);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SyncAfterDeployAsync_Throws_WhenDeployedStackHasPlugins_AndMultipleHostsExist()
    {
        var handler = new RecordingHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        var clientFactory = Substitute.For<IHttpClientFactory>();
        clientFactory.CreateClient("MfeHostClient").Returns(new HttpClient(handler));

        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new()
                {
                    ID = "host-1",
                    Names = ["/mfe-host-1"],
                    Labels = new Dictionary<string, string>
                    {
                        [MfeLabels.HostEnabled] = "true",
                        [PlatformHost.KeyLabel] = "key-for-tests"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                },
                new()
                {
                    ID = "host-2",
                    Names = ["/mfe-host-2"],
                    Labels = new Dictionary<string, string>
                    {
                        [MfeLabels.HostEnabled] = "true",
                        [PlatformHost.KeyLabel] = "key-for-tests"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                },
                new()
                {
                    ID = "plugin-1",
                    State = "running",
                    Names = ["/my-plugin"],
                    Labels = new Dictionary<string, string>
                    {
                        ["com.docker.compose.project"] = "my-stack",
                        ["app.mfe.entrypointPath"] = "remoteEntry.js",
                        ["app.mfe.displayName"] = "Plugin",
                        ["app.mfe.exposedModule"] = "./Module",
                        ["app.mfe.route"] = "/plugin"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                }
            ]));

        var sut = new MfeSyncService(
            dockerClient,
            clientFactory,
            new EnvironmentNotices(),
            Options.Create(new MfeOptions { RetryDelaySeconds = 0 }),
            Substitute.For<ILogger<MfeSyncService>>());

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.SyncAfterDeployAsync("my-network", "my-stack", CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SyncAfterDeployAsync_DoesNotThrow_WhenDeployedStackHasNoPlugins_AndNoHostExists()
    {
        var handler = new RecordingHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        var clientFactory = Substitute.For<IHttpClientFactory>();
        clientFactory.CreateClient("MfeHostClient").Returns(new HttpClient(handler));

        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new()
                {
                    ID = "svc-1",
                    State = "running",
                    Names = ["/my-service"],
                    Labels = new Dictionary<string, string>
                    {
                        ["com.docker.compose.project"] = "my-stack"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                }
            ]));

        var sut = new MfeSyncService(
            dockerClient,
            clientFactory,
            new EnvironmentNotices(),
            Options.Create(new MfeOptions { RetryDelaySeconds = 0 }),
            Substitute.For<ILogger<MfeSyncService>>());

        // Should not throw – no plugins, no host, just log and return.
        await sut.SyncAfterDeployAsync("my-network", "my-stack", CancellationToken.None);

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SyncAfterDeployAsync_SendsBestEffort_WhenDeployedStackHasNoPlugins()
    {
        var handler = new RecordingHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("error")
            }));

        var clientFactory = Substitute.For<IHttpClientFactory>();
        clientFactory.CreateClient("MfeHostClient").Returns(new HttpClient(handler));

        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new()
                {
                    ID = "host-1",
                    State = "running",
                    Names = ["/mfe-host"],
                    Labels = new Dictionary<string, string>
                    {
                        [MfeLabels.HostEnabled] = "true",
                        [PlatformHost.KeyLabel] = "key-for-tests"
                    },
                    Ports = [new Port { Type = "tcp", PrivatePort = 8080 }],
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                },
                new()
                {
                    ID = "svc-1",
                    State = "running",
                    Names = ["/my-service"],
                    Labels = new Dictionary<string, string>
                    {
                        ["com.docker.compose.project"] = "my-stack"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                }
            ]));

        var sut = new MfeSyncService(
            dockerClient,
            clientFactory,
            new EnvironmentNotices(),
            Options.Create(new MfeOptions { RetryDelaySeconds = 0 }),
            Substitute.For<ILogger<MfeSyncService>>());

        // Host returns 500 but stack has no plugins → best-effort, should not throw.
        // Retries all 5 attempts on 5xx before giving up silently.
        await sut.SyncAfterDeployAsync("my-network", "my-stack", CancellationToken.None);

        Assert.Equal(5, handler.Requests.Count);
    }

    [Fact]
    public async Task SyncAfterDeployAsync_RetriesAndThrows_WhenPluginStackAndHostFails()
    {
        var callCount = 0;
        var handler = new RecordingHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(callCount <= 5
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("starting up") }
                : new HttpResponseMessage(HttpStatusCode.OK));
        });
        var notices = new EnvironmentNotices();

        var clientFactory = Substitute.For<IHttpClientFactory>();
        clientFactory.CreateClient("MfeHostClient").Returns(new HttpClient(handler));

        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new()
                {
                    ID = "host-1",
                    State = "running",
                    Names = ["/mfe-host"],
                    Labels = new Dictionary<string, string>
                    {
                        [MfeLabels.HostEnabled] = "true",
                        [PlatformHost.KeyLabel] = "key-for-tests"
                    },
                    Ports = [new Port { Type = "tcp", PrivatePort = 8080 }],
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                },
                new()
                {
                    ID = "plugin-1",
                    State = "running",
                    Names = ["/my-plugin"],
                    Labels = new Dictionary<string, string>
                    {
                        ["com.docker.compose.project"] = "my-stack",
                        ["app.mfe.entrypointPath"] = "remoteEntry.js",
                        ["app.mfe.displayName"] = "Todo",
                        ["app.mfe.exposedModule"] = "./Module",
                        ["app.mfe.route"] = "/todo"
                    },
                    NetworkSettings = new SummaryNetworkSettings
                    {
                        Networks = new Dictionary<string, EndpointSettings>
                        {
                            ["my-network"] = new()
                        }
                    }
                }
            ]));

        var sut = new MfeSyncService(
            dockerClient,
            clientFactory,
            notices,
            Options.Create(new MfeOptions { RetryDelaySeconds = 0 }),
            Substitute.For<ILogger<MfeSyncService>>());

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            sut.SyncAfterDeployAsync("my-network", "my-stack", CancellationToken.None));

        // Should have retried 5 times total.
        Assert.Equal(5, callCount);

        // The environment shows the pending sync until a retry gets through.
        Assert.Equal("mfe-sync", Assert.Single(notices.For("my-network")).Source);
        await sut.RetryPendingAsync(CancellationToken.None);
        Assert.Empty(notices.For("my-network"));
    }

    /// <summary>
    /// Every container with app.* labels goes to the host with its labels and service, MFE or not,
    /// whoever started it: a stack the orchestrator deployed, a custom stack, a container outside
    /// Compose. No package: the host identifies the clients by the names in the labels.
    /// </summary>
    [Fact]
    public async Task SyncNetworkAsync_SendsTheAppLabelsOfAllContainers()
    {
        var handler = new RecordingHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var clientFactory = Substitute.For<IHttpClientFactory>();
        clientFactory.CreateClient("MfeHostClient").Returns(new HttpClient(handler));

        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);
        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                Container("host", new()
                {
                    [MfeLabels.HostEnabled] = "true",
                    [PlatformHost.KeyLabel] = "key-for-tests",
                    ["app.client"] = "core-platform-config",
                    ["com.docker.compose.project"] = "gaeco-core"
                }),
                Container("orch-usecase-server-1", new()
                {
                    ["com.docker.compose.project"] = "orch-usecase",
                    ["com.docker.compose.service"] = "usecase-server",
                    ["app.client"] = "core-use-case",
                    ["app.client.kafka"] = "true",
                    ["traefik.enable"] = "true"
                }),
                Container("orch-usecase-client-1", new()
                {
                    ["com.docker.compose.project"] = "orch-usecase",
                    ["com.docker.compose.service"] = "usecase-client",
                    ["app.client"] = "core-use-case",
                    ["app.mfe.entrypointPath"] = "remoteEntry.js",
                    ["app.mfe.displayName"] = "UseCases",
                    ["app.mfe.exposedModule"] = "App",
                    ["app.mfe.route"] = "/usecase"
                }),
                Container("custom-ui", new()
                {
                    ["com.docker.compose.project"] = "orch-custom",
                    ["com.docker.compose.service"] = "ui",
                    ["app.mfe.entrypointPath"] = "remoteEntry.js"
                }),
                Container("loose-server", new() { ["app.client"] = "app-loose" }),
                Container("postgres", new() { ["com.docker.compose.project"] = "access" })
            ]));

        var sut = new MfeSyncService(dockerClient, clientFactory, new EnvironmentNotices(),
            Options.Create(new MfeOptions()), Substitute.For<ILogger<MfeSyncService>>());

        await sut.SyncNetworkAsync("my-network", TestContext.Current.CancellationToken);

        var json = await handler.Requests.Single().Content!.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var root = JsonDocument.Parse(json).RootElement;
        var plugins = root.GetProperty("plugins").EnumerateArray().ToList();
        Assert.Equal(["core-use-case", null], plugins.Select(p => p.GetProperty("client").GetString()));
        Assert.All(plugins, p => Assert.False(p.TryGetProperty("packageId", out _)));
        var sent = root.GetProperty("containers").EnumerateArray()
            .Select(c => (Service: c.GetProperty("service").GetString(),
                Labels: c.GetProperty("labels").EnumerateObject().Select(l => l.Name).Order().ToList(),
                HasPackage: c.TryGetProperty("packageId", out _)))
            .ToList();
        Assert.Equal(["usecase-server", "usecase-client", "ui", "loose-server"], sent.Select(c => c.Service));
        Assert.Equal(["orch-usecase", "orch-usecase", "orch-custom", null],
            root.GetProperty("containers").EnumerateArray().Select(c => c.GetProperty("project").GetString()));
        Assert.Equal("gaeco-core", root.GetProperty("hostProject").GetString());
        Assert.Equal(["app.client", "app.client.kafka"], sent.Single(c => c.Service == "usecase-server").Labels);
        Assert.Contains("app.mfe.route", sent.Single(c => c.Service == "usecase-client").Labels);
        Assert.All(sent, c => Assert.False(c.HasPackage));
    }

    private static ContainerListResponse Container(string name, Dictionary<string, string> labels) => new()
    {
        ID = name,
        State = "running",
        Names = ["/" + name],
        Labels = labels,
        NetworkSettings = new SummaryNetworkSettings
        {
            Networks = new Dictionary<string, EndpointSettings> { ["my-network"] = new() }
        }
    };

}
