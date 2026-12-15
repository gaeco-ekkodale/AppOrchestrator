// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;
using System.Threading.Channels;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <inheritdoc cref="IOperationQueue"/>
public sealed class OperationQueue : IOperationQueue
{
    /// <summary>
    /// Bounded so a runaway caller cannot exhaust memory. The registry already refuses a
    /// second operation per project, so reaching this depth means hundreds of distinct
    /// stacks are being acted on at once.
    /// </summary>
    private const int Capacity = 256;

    private readonly Channel<OperationEnvelope> _channel =
        Channel.CreateBounded<OperationEnvelope>(new BoundedChannelOptions(Capacity)
        {
            // Wait rather than drop: every envelope in here has already been promised a 202.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });

    public ValueTask EnqueueAsync(OperationEnvelope envelope, CancellationToken ct = default) =>
        _channel.Writer.WriteAsync(envelope, ct);

    public IAsyncEnumerable<OperationEnvelope> ReadAllAsync(CancellationToken ct) =>
        _channel.Reader.ReadAllAsync(ct);
}
