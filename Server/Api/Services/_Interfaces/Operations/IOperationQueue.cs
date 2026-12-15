// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

/// <summary>
/// Hands accepted operations from request threads to the background workers.
/// </summary>
public interface IOperationQueue
{
    /// <summary>
    /// Queues the operation. Waits for room when the queue is full rather than dropping work.
    /// </summary>
    ValueTask EnqueueAsync(OperationEnvelope envelope, CancellationToken ct = default);

    /// <summary>Yields queued operations until the server shuts down.</summary>
    IAsyncEnumerable<OperationEnvelope> ReadAllAsync(CancellationToken ct);
}
