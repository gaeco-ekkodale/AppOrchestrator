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
/// Runtime lifecycle state of a stack.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StackStatus
{
    /// <summary>
    /// Current state could not be determined.
    /// </summary>
    Unknown,

    /// <summary>
    /// Stack is currently being deployed.
    /// </summary>
    Installing,

    /// <summary>
    /// All containers run, and none of them reports a healthcheck result.
    /// </summary>
    Running,

    /// <summary>
    /// Some but not all containers are running.
    /// </summary>
    Partial,

    /// <summary>
    /// Stack containers are stopped but resources still exist.
    /// </summary>
    Stopped,

    /// <summary>
    /// Stack is currently being updated.
    /// </summary>
    Updating,

    /// <summary>
    /// Last operation failed.
    /// </summary>
    Failed,

    /// <summary>
    /// Containers are coming up (created or restarting), or a start is in progress.
    /// </summary>
    Starting,

    /// <summary>
    /// A stop is in progress.
    /// </summary>
    Stopping,

    /// <summary>
    /// The stack is being removed.
    /// </summary>
    Deleting,

    /// <summary>
    /// All containers run, but at least one fails its healthcheck.
    /// </summary>
    Unhealthy,

    /// <summary>
    /// All containers run and every healthcheck passes, with at least one container
    /// actually having a healthcheck.
    /// </summary>
    Healthy,

    /// <summary>
    /// All containers stopped and at least one exited with a non-zero code.
    /// </summary>
    Error
}

/// <summary>
/// Source type of a stack entry.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StackSource
{
    /// <summary>
    /// Stack deployed from an app store / registry package.
    /// </summary>
    AppStore,

    /// <summary>
    /// Stack deployed from a custom compose definition.
    /// </summary>
    CustomCompose,

    /// <summary>
    /// Stack discovered from Docker runtime without a managed DB entry.
    /// </summary>
    External
}

/// <summary>
/// API response model with stack overview information.
/// </summary>
public class StackDTO
{
    /// <summary>
    /// User-defined stack name.
    /// </summary>
    public string StackName { get; set; } = string.Empty;

    /// <summary>
    /// Docker Compose project name.
    /// </summary>
    public string DockerProjectName { get; set; } = string.Empty;

    /// <summary>
    /// Optional id of the source app registry.
    /// </summary>
    public Guid? AppRegistryId { get; set; }

    /// <summary>
    /// Optional display name of the source app registry.
    /// </summary>
    public string? AppRegistryName { get; set; }

    /// <summary>
    /// Optional name of the network this stack is assigned to.
    /// </summary>
    public string? NetworkName { get; set; }

    /// <summary>
    /// Package identifier from the registry.
    /// </summary>
    public string? PackageId { get; set; } = string.Empty;

    /// <summary>
    /// Deployed package version.
    /// </summary>
    public string? PackageVersion { get; set; } = string.Empty;

    /// <summary>A protected stack cannot be deleted, nor its data, until the protection is lifted.</summary>
    public bool IsProtected { get; set; }

    /// <summary>
    /// Current runtime status.
    /// </summary>
    public StackStatus Status { get; set; }

    /// <summary>
    /// Source type of the stack.
    /// </summary>
    public StackSource Source { get; set; }

    /// <summary>
    /// Number of containers belonging to the stack, running or not.
    /// </summary>
    public int ContainerCount { get; set; }

    /// <summary>
    /// Number of containers currently running. Explains a <see cref="StackStatus.Partial"/>
    /// status without requiring a second request.
    /// </summary>
    public int RunningContainerCount { get; set; }

    /// <summary>
    /// The operation working on this stack right now, if any. Lets the client follow work it
    /// did not start itself - a deployment another browser tab or another user kicked off.
    /// </summary>
    public Guid? ActiveOperationId { get; set; }

    /// <summary>
    /// The newest operation for this stack that still has something to show - one that is
    /// running, or one that failed or was cancelled. After a failure this is how the client
    /// reaches the output that explains it.
    ///
    /// A successful operation is deliberately not reported here. Its transcript is dropped the
    /// moment it succeeds, so there would be nothing behind the link the client puts on it.
    /// </summary>
    public Guid? LastOperationId { get; set; }

    /// <summary>The warnings of the newest operation, e.g. a plugin host sync that is still pending.</summary>
    public List<string> LastOperationWarnings { get; set; } = [];

    /// <summary>
    /// The operation that holds this stack, so no other action is accepted: a queued or
    /// running one, or one a restart interrupted that waits to be released.
    /// </summary>
    public OperationDTO? BlockingOperation { get; set; }

    /// <summary>
    /// UTC creation timestamp.
    /// </summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>
    /// UTC timestamp of the last update.
    /// </summary>
    public DateTime? UpdatedAt { get; set; }
}
