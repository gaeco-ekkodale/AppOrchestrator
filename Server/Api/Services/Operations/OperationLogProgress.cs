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
using Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

namespace Gaeco.AppOrchestrator.Api.Services.Operations;

/// <summary>
/// Feeds compose output into an operation's transcript, keeping the stdout/stderr distinction
/// so the client can style them differently.
///
/// Deliberately not <see cref="Progress{T}"/>: that one posts each callback to the thread pool
/// when there is no synchronisation context, which is exactly the situation inside a background
/// worker — and it would let log lines arrive out of order. A transcript whose lines are
/// shuffled is worse than no transcript.
/// </summary>
public sealed class OperationLogProgress(IOperationContext context) : IProgress<ComposeOutputLine>
{
    public void Report(ComposeOutputLine value) => context.Log(value.Stream, value.Text);
}
