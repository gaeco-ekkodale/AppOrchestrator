// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Shared.DTOs;

/// <summary>
/// One line of output produced while an operation runs.
///
/// This is the transcript the user watches during a deployment. It is what turns "it failed"
/// into "it failed pulling this image", so it is kept even after the operation has ended —
/// for as long as the operation itself is kept.
/// </summary>
public class OperationLogLine
{
    /// <summary>The stream of a warning: something the user should know although the operation succeeds.</summary>
    public const string WarningStream = "warning";

    /// <summary>The operation that produced the line.</summary>
    public Guid OperationId { get; set; }

    /// <summary>
    /// Position in the transcript, starting at 0. Lets a client that reconnects ask for
    /// everything after what it already has, and keeps ordering unambiguous.
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// Which stream the line came from: <c>stdout</c> or <c>stderr</c>. Docker writes progress
    /// to stderr, so this is a rendering hint, not a severity; <see cref="WarningStream"/> is one.
    /// </summary>
    public string Stream { get; set; } = "stdout";

    /// <summary>The line itself, without a trailing newline.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>When the line was captured.</summary>
    public DateTime Timestamp { get; set; }
}
