// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Core.Exceptions;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Storage;
using Gaeco.AppOrchestrator.Api.Services.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging;
using NSubstitute;
using ContainerState = Gaeco.AppOrchestrator.Api.Shared.DTOs.ContainerState;

namespace Gaeco.AppOrchestrator.Api.Tests.Services.Docker;

public class DockerProjectServiceTests
{
    [Fact]
    public async Task StartProjectAsync_ThrowsDockerOperationException_WhenComposeFailsForManagedStack()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var stackRepo = Substitute.For<IStackRepository>();
        var composeExecutor = Substitute.For<IComposeOperationExecutor>();
        var fileService = Substitute.For<IFileService>();

        stackRepo.GetAsync("orch-demo", Arg.Any<CancellationToken>())
            .Returns(new CustomStack { StackName = "Orch Demo", DockerProjectName = "orch-demo", NetworkName = "shared-net" });
        fileService.GetInternalWorkspacePath("orch-demo").Returns("C:\\tmp\\orch-demo");
        composeExecutor.ExecuteStartAsync(Arg.Any<string>(), "orch-demo", "shared-net", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(
                new DockerOperationException("orch-demo", "up -d (start)", "compose failed")));

        var sut = new DockerProjectService(
            Substitute.For<ILogger<DockerProjectService>>(),
            dockerClient,
            composeExecutor,
            stackRepo,
            fileService);

        await Assert.ThrowsAsync<DockerOperationException>(() => sut.StartProjectAsync("orch-demo", CancellationToken.None));
    }

    [Fact]
    public async Task RestartProjectAsync_ThrowsInvalidOperationException_WhenExternalProjectHasNoContainers()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        var stackRepo = Substitute.For<IStackRepository>();
        stackRepo.GetAsync("orch-external", Arg.Any<CancellationToken>()).Returns((Stack?)null);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([]));

        var sut = new DockerProjectService(
            Substitute.For<ILogger<DockerProjectService>>(),
            dockerClient,
            Substitute.For<IComposeOperationExecutor>(),
            stackRepo,
            Substitute.For<IFileService>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.RestartProjectAsync("orch-external", CancellationToken.None));
    }

    [Fact]
    public async Task GetProjectStatusAsync_ReturnsPartial_WhenSomeContainersAreRunning()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new() { ID = "a", State = "running" },
                new() { ID = "b", State = "exited" }
            ]));

        var sut = new DockerProjectService(
            Substitute.For<ILogger<DockerProjectService>>(),
            dockerClient,
            Substitute.For<IComposeOperationExecutor>(),
            Substitute.For<IStackRepository>(),
            Substitute.For<IFileService>());

        var status = await sut.GetProjectStatusAsync("orch-demo", CancellationToken.None);

        Assert.Equal(StackStatus.Partial, status);
    }

    [Fact]
    public async Task ListComposeProjectNamesAsync_ReturnsDistinctNonEmptyNames()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new() { Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = "orch-a" } },
                new() { Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = "orch-b" } },
                new() { Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = "orch-a" } },
                new() { Labels = new Dictionary<string, string>() }
            ]));

        var sut = new DockerProjectService(
            Substitute.For<ILogger<DockerProjectService>>(),
            dockerClient,
            Substitute.For<IComposeOperationExecutor>(),
            Substitute.For<IStackRepository>(),
            Substitute.For<IFileService>());

        var names = await sut.ListComposeProjectNamesAsync(CancellationToken.None);

        Assert.Equal(2, names.Count);
        Assert.Contains("orch-a", names);
        Assert.Contains("orch-b", names);
    }

    [Fact]
    public async Task GetAllProjectStatesAsync_GroupsEveryProject_WithASingleDockerCall()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new() { ID = "a", State = "running", Status = "Up 2 hours (healthy)",
                        Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = "orch-a" } },
                new() { ID = "b", State = "exited", Status = "Exited (137) 3 minutes ago",
                        Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = "orch-a" } },
                new() { ID = "c", State = "running", Status = "Up 3 days",
                        Labels = new Dictionary<string, string> { ["com.docker.compose.project"] = "orch-b" } },
                // Containers outside any compose project are not part of a stack.
                new() { ID = "d", State = "running", Status = "Up 1 hour", Labels = new Dictionary<string, string>() }
            ]));

        var sut = new DockerProjectService(
            Substitute.For<ILogger<DockerProjectService>>(),
            dockerClient,
            Substitute.For<IComposeOperationExecutor>(),
            Substitute.For<IStackRepository>(),
            Substitute.For<IFileService>());

        var snapshot = await sut.GetAllProjectStatesAsync(CancellationToken.None);

        // The entire point: listing must not scale in Docker round-trips.
        await containers.Received(1)
            .ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>());

        Assert.True(snapshot.DockerReachable);
        Assert.Equal(2, snapshot.Projects.Count);

        var a = snapshot.For("orch-a");
        Assert.Equal(2, a.ContainerCount);
        Assert.Equal(1, a.RunningCount);
        Assert.Equal(ContainerState.Healthy, a.Containers[0].State);
        Assert.Equal(137, a.Containers[1].ExitCode);

        // A project nobody asked about yields an empty state rather than a missing key.
        Assert.Empty(snapshot.For("does-not-exist").Containers);
    }

    [Fact]
    public async Task GetAllProjectStatesAsync_DoesNotCountAFinishedOneShotJobAsMissing()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);
        var labels = new Dictionary<string, string> { ["com.docker.compose.project"] = "orch-jobs" };
        var (service, job, stoppedService) = ($"svc-{Guid.NewGuid()}", $"job-{Guid.NewGuid()}", $"stopped-{Guid.NewGuid()}");

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new() { ID = service, State = "running", Status = "Up 2 hours", Labels = labels },
                new() { ID = job, State = "exited", Status = "Exited (0) 2 hours ago", Labels = labels },
            ]));
        containers.InspectContainerAsync(job, Arg.Any<CancellationToken>())
            .Returns(Inspection(RestartPolicyKind.No));

        var sut = new DockerProjectService(
            Substitute.For<ILogger<DockerProjectService>>(),
            dockerClient,
            Substitute.For<IComposeOperationExecutor>(),
            Substitute.For<IStackRepository>(),
            Substitute.For<IFileService>());

        var state = (await sut.GetAllProjectStatesAsync(CancellationToken.None)).For("orch-jobs");

        Assert.Equal(1, state.ContainerCount);
        Assert.Equal(1, state.RunningCount);
        Assert.Equal(StackStatus.Running, StackStatusEvaluator.Evaluate(state));

        // A service Docker keeps running is missing when it exited, whatever its exit code.
        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IList<ContainerListResponse>>([
                new() { ID = service, State = "running", Status = "Up 2 hours", Labels = labels },
                new() { ID = stoppedService, State = "exited", Status = "Exited (0) 1 minute ago", Labels = labels },
            ]));
        containers.InspectContainerAsync(stoppedService, Arg.Any<CancellationToken>())
            .Returns(Inspection(RestartPolicyKind.UnlessStopped));

        state = (await sut.GetAllProjectStatesAsync(CancellationToken.None)).For("orch-jobs");
        Assert.Equal(StackStatus.Partial, StackStatusEvaluator.Evaluate(state));
    }

    private static ContainerInspectResponse Inspection(RestartPolicyKind policy)
        => new() { HostConfig = new HostConfig { RestartPolicy = new RestartPolicy { Name = policy } } };

    [Fact]
    public async Task GetAllProjectStatesAsync_ReportsDockerUnreachable_InsteadOfFailing()
    {
        var dockerClient = Substitute.For<IDockerClient>();
        var containers = Substitute.For<IContainerOperations>();
        dockerClient.Containers.Returns(containers);

        containers.ListContainersAsync(Arg.Any<ContainersListParameters>(), Arg.Any<CancellationToken>())
            .Returns<Task<IList<ContainerListResponse>>>(_ => throw new HttpRequestException("socket gone"));

        var sut = new DockerProjectService(
            Substitute.For<ILogger<DockerProjectService>>(),
            dockerClient,
            Substitute.For<IComposeOperationExecutor>(),
            Substitute.For<IStackRepository>(),
            Substitute.For<IFileService>());

        var snapshot = await sut.GetAllProjectStatesAsync(CancellationToken.None);

        // "Cannot tell" must stay distinguishable from "no stacks".
        Assert.False(snapshot.DockerReachable);
        Assert.Empty(snapshot.Projects);
    }
}
