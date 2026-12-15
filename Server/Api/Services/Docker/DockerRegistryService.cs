// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Docker.DotNet;
using Docker.DotNet.Models;

namespace Gaeco.AppOrchestrator.Api.Services.Docker;

/// <inheritdoc cref="IDockerRegistryService"/>
public class DockerRegistryService(
    ILogger<DockerRegistryService> logger,
    IDockerClient dockerClient,
    IDockerCliRunner cliRunner)
    : IDockerRegistryService
{
    // -----------------------------------------------------------------------
    // Registry authentication
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public async Task<(bool Success, string Message)> LoginAsync(string serverAddress, string username, string password, CancellationToken ct = default)
    {
        try
        {
            await dockerClient.System.AuthenticateAsync(
                new AuthConfig
                {
                    ServerAddress = serverAddress,
                    Username = username,
                    Password = password
                },
                ct);

            await RunDockerLoginAsync(serverAddress, username, password, ct);
            logger.LogInformation("Docker login succeeded for {Registry}", serverAddress);
            return (true, "Login Succeeded");
        }
        catch (DockerApiException ex)
        {
            logger.LogWarning("Docker login failed for {Registry}: {Error}", serverAddress, ex.Message);
            return (false, DockerCallGuard.Describe(ex));
        }
        catch (InvalidOperationException ex)
        {
            // The CLI rejected the credentials; already logged in RunDockerLoginAsync.
            return (false, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error during docker login for {Registry}", serverAddress);
            return (false, ex.Message);
        }
    }

    /// <inheritdoc/>
    public async Task LogoutAsync(string serverAddress, CancellationToken ct = default)
    {
        await RunDockerLogoutAsync(serverAddress, ct);
        logger.LogInformation("Docker logout succeeded for {Registry}", serverAddress);
    }

    /// <inheritdoc/>
    public async Task<(bool Success, string Message)> TestRegistryAsync(string serverAddress, string username, string password, CancellationToken ct = default)
    {
        try
        {
            await dockerClient.System.AuthenticateAsync(
                new AuthConfig
                {
                    ServerAddress = serverAddress,
                    Username = username,
                    Password = password
                },
                ct);

            return (true, "Login successful.");
        }
        catch (DockerApiException ex)
        {
            return (false, DockerCallGuard.Describe(ex));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error during docker login test for {Registry}", serverAddress);
            return (false, ex.Message);
        }
    }

    // -----------------------------------------------------------------------
    // Docker CLI helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Runs <c>docker login</c> so the credential lands in the daemon's config file, which is
    /// what later image pulls use.
    /// </summary>
    /// <exception cref="InvalidOperationException">The CLI rejected the credentials.</exception>
    private async Task RunDockerLoginAsync(string serverAddress, string username, string password, CancellationToken ct)
    {
        // The password is never an argument — it goes over stdin.
        var result = await cliRunner.RunAsync(
            ["login", serverAddress, "-u", username, "--password-stdin"],
            password,
            ct);

        if (result.ExitCode == 0)
            return;

        // Previously this was only logged, so LoginAsync reported success for a failed login
        // and the registry was stored despite unusable credentials.
        var message = string.IsNullOrWhiteSpace(result.Stderr)
            ? $"docker login exited with code {result.ExitCode}."
            : result.Stderr.Trim();

        logger.LogWarning("docker login CLI failed for {Registry}: {Error}", serverAddress, message);
        throw new InvalidOperationException(message);
    }

    private async Task RunDockerLogoutAsync(string serverAddress, CancellationToken ct)
    {
        var result = await cliRunner.RunAsync(["logout", serverAddress], ct: ct);

        // A stale credential breaks nothing, so a failed logout stays warn-only.
        if (result.ExitCode != 0)
            logger.LogWarning("docker logout CLI failed for {Registry}: {Error}", serverAddress, result.Stderr);
    }
}
