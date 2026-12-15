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
/// What a queued operation does. One value per endpoint that hands work to the queue.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OperationKind
{
    CreateStack,
    CreateCustomStack,
    CloneStack,
    UpdateStack,
    UpdateStackCompose,
    DeleteStack,
    DeleteStackVolumes,
    StartStack,
    StopStack,
    RestartStack,
    RedeployStack,
    BackupStack,
    RestoreStack,
    RestoreStackAsNew,
    ExportBackup,
    BackupEnvironment,
    RestoreEnvironment,
    RenameStack,
    ApplyBlueprint,
    RenewCredentials,
    ResumeDeployment
}

/// <summary>
/// Lifecycle of a queued operation.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OperationState
{
    /// <summary>Accepted and waiting for a worker.</summary>
    Queued,

    /// <summary>A worker is executing it.</summary>
    Running,

    /// <summary>Finished without error.</summary>
    Succeeded,

    /// <summary>Finished with an error; see <see cref="OperationDTO.Error"/>.</summary>
    Failed,

    /// <summary>Aborted before it finished, typically by a server shutdown.</summary>
    Canceled,

    /// <summary>
    /// The server stopped while it was queued or running. Its stack stays locked until an
    /// operator has checked it and released it.
    /// </summary>
    Interrupted
}

/// <summary>
/// A unit of Docker work the API accepted but has not necessarily finished.
///
/// The live state is held in memory while the server runs; every change is also stored,
/// so the history of a stack and an operation interrupted by a restart stay readable.
/// </summary>
public class OperationDTO
{
    /// <summary>Identifies the operation for polling and for the event stream.</summary>
    public Guid Id { get; set; }

    /// <summary>What the operation does.</summary>
    public OperationKind Kind { get; set; }

    /// <summary>How far it has got.</summary>
    public OperationState State { get; set; }

    /// <summary>Docker Compose project the operation works on. At most one operation runs per project.</summary>
    public string ProjectName { get; set; } = string.Empty;

    /// <summary>Display name of the stack, when known at enqueue time.</summary>
    public string? StackName { get; set; }

    /// <summary>What the operation is doing right now, e.g. <c>Pulling images</c>.</summary>
    public string? Step { get; set; }

    /// <summary>When the operation was accepted.</summary>
    public DateTime EnqueuedAt { get; set; }

    /// <summary>When a worker picked it up.</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>When it reached a terminal state.</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>
    /// The failure text, as plain as the synchronous error response would have been —
    /// Docker's own output where Docker is what failed.
    /// </summary>
    public string? Error { get; set; }

    /// <summary>Who started the operation, when known.</summary>
    public string? RequestedBy { get; set; }

    /// <summary>Further projects the operation holds, e.g. the stacks of an environment it backs up.</summary>
    public List<string> AlsoClaimed { get; set; } = [];

    /// <summary>When an operator released the stack of an interrupted operation.</summary>
    public DateTime? ReleasedAt { get; set; }

    /// <summary>When someone asked the operation to stop; it still runs until the handler notices.</summary>
    public DateTime? CancelRequestedAt { get; set; }

    /// <summary>
    /// What the user should know although the operation may have succeeded, e.g. a follow-up
    /// step that failed and will be retried.
    /// </summary>
    public List<string> Warnings { get; set; } = [];

    /// <summary>The resulting stack, for operations that produce one.</summary>
    public StackDTO? Result { get; set; }

    /// <summary>
    /// Identifies the server process. A client that sees this change knows the operations
    /// it was tracking are gone and it should re-read the live stack state.
    /// </summary>
    public Guid ServerInstanceId { get; set; }
}
