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
using Gaeco.AppOrchestrator.Api.Services._Interfaces;
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Docker;
using Gaeco.AppOrchestrator.Api.Shared.DTOs;
using Gaeco.AppOrchestrator.Api.Shared.Mappers;
using Gaeco.AppOrchestrator.Api.Shared.Utils;
using Gaeco.AppOrchestrator.Domain.Models;
using Gaeco.AppOrchestrator.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.AppOrchestrator.Api.Endpoints.Networks;

public class CreateNetworkRequest
{
    /// <summary>
    /// User-facing name used as both the display label and the Docker network name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Shared environment variables to inject into every stack on this network.
    /// </summary>
    public List<EnvironmentVariableInput> EnvironmentVariables { get; set; } = [];

    /// <summary>
    /// Allowed version suffixes for update-channel filtering.
    /// Empty list means all versions are allowed.
    /// </summary>
    public List<string> AllowedVersionSuffixes { get; set; } = [];

    /// <summary>Whether packages marked as pre-release may be installed. Default: yes.</summary>
    public bool AllowPreReleases { get; set; } = true;

    /// <summary>Refuse packages whose images have no fixed tag. Default: no.</summary>
    public bool RequireFixedImageTags { get; set; }

    /// <summary>Whether a stack may be updated to an older version. Default: yes.</summary>
    public bool AllowDowngrade { get; set; } = true;
}

/// <summary>
/// Input model for a single environment variable key-value pair.
/// </summary>
public class EnvironmentVariableInput
{
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The value. For a secret on update, <c>null</c> keeps the stored one - the caller never
    /// gets to see it, so it cannot send it back.
    /// </summary>
    public string? Value { get; set; } = string.Empty;

    /// <summary>Stores the value encrypted and never returns it.</summary>
    public bool IsSecret { get; set; }

    public SharedVariableInput ToInput() => new(Name, Value, IsSecret);
}

public class CreateNetworkRequestValidator : Validator<CreateNetworkRequest>
{
    public CreateNetworkRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(256)
            .Matches(@"^[a-zA-Z0-9][a-zA-Z0-9_.\-]*$")
            .WithMessage("Network name may only contain alphanumeric characters, underscores, dots and hyphens, and must start with a letter or digit.");

        RuleForEach(x => x.EnvironmentVariables).ChildRules(ev =>
        {
            ev.RuleFor(e => e.Name).NotEmpty().MaximumLength(100);
            ev.RuleFor(e => e.Value).NotNull().MaximumLength(500);
        });
    }
}

/// <summary>
/// Creates a Docker network and persists the entry in the database.
///
/// Workflow:
/// 1. Check for name conflict in DB
/// 2. Create the network in Docker
/// 3. Persist entry with the Docker-assigned network ID
/// </summary>
public class CreateNetwork(
    INetworkRepository networkRepository,
    IDockerNetworkService dockerNetworkService,
    IValueProtector protector,
    IEnumerable<IEnvironmentLifecycleHook> hooks,
    IEnvironmentNotices notices,
    ILogger<CreateNetwork> logger)
    : Endpoint<CreateNetworkRequest, NetworkDTO, NetworkMapper>
{
    public override void Configure()
    {
        Post("networks");
        Summary(s =>
        {
            s.Summary = "Create network.";
            s.Description = "Creates a Docker bridge network with the given name and saves it to the database. The name is immutable and serves as the stable identifier in both Docker and the database.";
            s.Response<NetworkDTO>(201, "Network created in Docker and persisted.");
            s.Response(400, "Validation failed.");
            s.Response(401, "The caller is not authenticated.");
            s.Response(409, "A network with this name already exists.");
        });
    }

    public override async Task HandleAsync(CreateNetworkRequest req, CancellationToken ct)
    {
        var existing = await networkRepository.GetByNameAsync(req.Name, ct);
        if (existing is not null)
        {
            ThrowError("A network with this name already exists.", 409);
            return;
        }

        // Create the Docker network only when it does not already exist.
        // If it already exists externally (e.g. created via CLI or another compose stack)
        // we simply register it in the orchestrator without touching Docker.
        var alreadyExistsInDocker = await dockerNetworkService.ExistsAsync(req.Name, ct);
        if (!alreadyExistsInDocker)
            await dockerNetworkService.CreateNetworkAsync(req.Name, ct);

        var network = new Network
        {
            Name = req.Name,
            EnvironmentVariables = SharedVariables.Apply(
                [], req.EnvironmentVariables.Select(ev => ev.ToInput()), protector).Variables,
            AllowedVersionSuffixes = req.AllowedVersionSuffixes
                .Where(s => s is not null)
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(s => new AllowedVersionSuffix { Suffix = s })
                .ToList(),
            AllowPreReleases = req.AllowPreReleases,
            RequireFixedImageTags = req.RequireFixedImageTags,
            AllowDowngrade = req.AllowDowngrade,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await networkRepository.AddAsync(network, ct);
        await RunHooksAsync(network.Name, ct);
        await Send.ResponseAsync(NetworkMapper.WithNotices(Map.FromEntity(network), notices), 201, ct);
    }

    /// <summary>
    /// What the environment needs outside Docker. A failure leaves the environment as it is
    /// and shows as a notice on it, so the operator sees what to set up by hand.
    /// </summary>
    private async Task RunHooksAsync(string environment, CancellationToken ct)
    {
        foreach (var hook in hooks)
        {
            try
            {
                await hook.OnEnvironmentCreatedAsync(environment, ct);
                notices.Set(environment, hook.Name, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "{Hook} failed for the new environment {Environment}.", hook.Name, environment);
                notices.Set(environment, hook.Name, ex.Message);
            }
        }
    }
}
