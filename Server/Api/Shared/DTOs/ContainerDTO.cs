// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Json.Serialization;

namespace Gaeco.AppOrchestrator.Api.Shared.DTOs;

/// <summary>
/// The state of a container, as a single value the way <c>docker ps</c> presents it:
/// the lifecycle state with the healthcheck result folded in.
///
/// Docker keeps lifecycle and health apart internally, but a consumer showing two
/// independent fields has to decide which one wins — so they are combined here once.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContainerState
{
    /// <summary>Docker reported a state this version does not know.</summary>
    Unknown,

    /// <summary>Created but never started.</summary>
    Created,

    /// <summary>Restarting after an exit.</summary>
    Restarting,

    /// <summary>Running, with its healthcheck still in the starting grace period.</summary>
    Starting,

    /// <summary>Running, and passing its healthcheck.</summary>
    Healthy,

    /// <summary>Running, without a healthcheck to judge it by.</summary>
    Running,

    /// <summary>Running, but failing its healthcheck.</summary>
    Unhealthy,

    /// <summary>Paused.</summary>
    Paused,

    /// <summary>Being removed.</summary>
    Removing,

    /// <summary>Stopped. See <see cref="ContainerDTO.ExitCode"/> for whether that was clean.</summary>
    Exited,

    /// <summary>Docker could not stop or remove it.</summary>
    Dead
}

/// <summary>
/// Represents a single Docker container that belongs to a compose stack.
/// </summary>
public class ContainerDTO
{
    /// <summary>Short Docker container ID (12 characters).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Container name without the leading slash.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Compose service name (label com.docker.compose.service).</summary>
    public string Service { get; set; } = string.Empty;

    /// <summary>Image name and tag.</summary>
    public string Image { get; set; } = string.Empty;

    /// <summary>
    /// The container's state, with its healthcheck result folded in. Derived from
    /// <see cref="Status"/> in list responses and from the container inspection in the
    /// detail view.
    /// </summary>
    public ContainerState State { get; set; }

    /// <summary>
    /// Docker's own status line, e.g. <c>Up 2 hours (healthy)</c> or
    /// <c>Exited (137) 3 minutes ago</c>. Carries the uptime that <see cref="State"/> drops.
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Exit code of a stopped container. <c>null</c> while it is still running.</summary>
    public int? ExitCode { get; set; }

    /// <summary>When the container was last started. Detail view only.</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>When the container last stopped. Detail view only.</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>How often Docker restarted the container. Detail view only.</summary>
    public int? RestartCount { get; set; }

    /// <summary>Consecutive failed healthchecks. Detail view only.</summary>
    public int? FailingStreak { get; set; }

    /// <summary>
    /// Output of the last healthcheck, trimmed to its tail. Detail view only;
    /// this is what tells an operator why a container is unhealthy.
    /// </summary>
    public string? HealthMessage { get; set; }

    /// <summary>Published port mappings, e.g. "0.0.0.0:8080->80/tcp".</summary>
    public List<string> Ports { get; set; } = [];

    /// <summary>
    /// Frontend URL derived from the Traefik router rule label
    /// (<c>traefik.http.routers.&lt;name&gt;.rule=Host(`hostname`)</c>).
    /// <c>null</c> when no Traefik router rule label is present on the container.
    /// </summary>
    public string? TraefikUrl { get; set; }
}
