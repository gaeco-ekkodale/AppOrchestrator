// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Module.Mfe;

/// <summary>
/// Configuration for the micro-frontend module, bound from the <c>Modules:Mfe</c> section.
///
/// The defaults are what the orchestrator did before the module existed, so an installation
/// that never sets any of this behaves exactly as it always has.
/// </summary>
public sealed class MfeOptions
{
    public const string SectionName = "Modules:Mfe";

    /// <summary>
    /// Whether the module is registered at all. Off means nothing is registered: no hook, no
    /// listener, no HTTP client - not a disabled service that still sits in the container.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Whether to watch the Docker event stream. Off leaves the after-deploy sync in place but
    /// stops reacting to containers that start, stop or vanish on their own - useful where the
    /// orchestrator is the only thing touching Docker.
    /// </summary>
    public bool EventListenerEnabled { get; set; } = true;

    /// <summary>
    /// Whether a plugin host that cannot be synced after a deploy is reported on the operation.
    ///
    /// On (the default) the operation succeeds with a warning: a stack whose plugins never reach
    /// the host is deployed but invisible in the shell. Off leaves it to the log and the
    /// environment's notice - appropriate where the host is expected to be absent.
    ///
    /// Either way the stack stays deployed, the environment shows the pending sync and the sync
    /// is retried. The operation itself does not fail over it.
    /// </summary>
    public bool BlockDeploymentOnSyncFailure { get; set; } = true;

    /// <summary>How often a sync that failed is tried again, in seconds; 0 turns the retry off.</summary>
    public int PendingSyncRetrySeconds { get; set; } = 60;

    /// <summary>Path on the platform host that receives the snapshot.</summary>
    public string HostSyncPath { get; set; } = "/api/snapshot";

    /// <summary>How often to retry a snapshot before giving up.</summary>
    public int MaxRetries { get; set; } = 5;

    /// <summary>How long to wait between attempts.</summary>
    public int RetryDelaySeconds { get; set; } = 5;

    /// <summary>
    /// How long a sync waits before reading the container state. A <c>docker compose up</c>
    /// emits one event per container, and every event would otherwise push its own snapshot.
    /// </summary>
    public int SyncDebounceMilliseconds { get; set; } = 500;
}
