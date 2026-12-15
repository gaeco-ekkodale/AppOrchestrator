// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Core.Options;

/// <summary>
/// Configuration for the Orchestrator runtime behaviour.
/// </summary>
public class OrchestratorOptions
{
    public const string SectionName = "Orchestrator";

    /// <summary>
    /// Root directory of the orchestrator volume mount.
    /// In production this matches the container-side of the Docker volume bind-mount,
    /// e.g. ./volumes/orchestrator:/orchestrator  ->  /orchestrator
    /// For local development without Docker set this to the host-side path,
    /// e.g. ./volumes/orchestrator (relative to the project root).
    /// </summary>
    public string RootPath { get; set; } = "/orchestrator";

    /// <summary>
    /// Name of the external Traefik Docker network that is injected as
    /// TRAEFIK_NETWORK into every compose run.
    /// </summary>
    public string TraefikNetwork { get; set; } = string.Empty;

    /// <summary>
    /// Full URI for the Docker daemon endpoint.
    /// Used both by the Docker.DotNet API client and as DOCKER_HOST for CLI sub-processes.
    ///
    /// Linux / Docker container (default):
    ///   unix:///var/run/docker.sock
    ///   -> matches the bind-mount: /var/run/docker.sock:/var/run/docker.sock
    ///
    /// Windows - local development with Docker Desktop (Visual Studio):
    ///   npipe://./pipe/docker_engine
    /// </summary>
    public string DockerHostUri { get; set; } = "unix:///var/run/docker.sock";

    /// <summary>
    /// Time budget for a single <c>docker compose</c> CLI invocation. When it elapses the
    /// process tree is killed and a timeout error is reported.
    /// Without this a hanging image pull would keep an HTTP request open indefinitely.
    /// </summary>
    public TimeSpan ComposeCommandTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Executable used to invoke the Docker CLI. Overridable mainly so tests can substitute a
    /// long-running dummy process to exercise the timeout path.
    /// </summary>
    public string DockerCliPath { get; set; } = "docker";

    /// <summary>How many revisions of a stack's values are kept. 0 keeps all.</summary>
    public int RevisionRetention { get; set; } = 20;

    /// <summary>How long finished operations stay in the history.</summary>
    public TimeSpan OperationHistoryRetention { get; set; } = TimeSpan.FromDays(90);

    /// <summary>
    /// Where backups are stored. Defaults to <c>{RootPath}/backups</c>; outside the workspaces,
    /// so renaming or deleting a stack does not take its backups with it.
    /// </summary>
    public string? BackupRoot { get; set; }

    /// <summary>Manual backups kept per stack.</summary>
    public int BackupRetentionManual { get; set; } = 5;

    /// <summary>Scheduled backups kept per stack.</summary>
    public int BackupRetentionScheduled { get; set; } = 7;

    /// <summary>Backups taken before an update, kept per stack.</summary>
    public int BackupRetentionBeforeUpdate { get; set; } = 3;

    /// <summary>Safety backups taken before a restore, kept per stack.</summary>
    public int BackupRetentionBeforeRestore { get; set; } = 3;
}
