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
using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;

/// <summary>
/// Handles backup creation, atomic application, and rollback of stack workspace files
/// during version update operations.
///
/// Before writing new files the service snapshots the current workspace; if the
/// subsequent <c>docker compose up -d</c> fails the snapshot is restored automatically.
/// Old snapshots exceeding the configured retention limit are pruned after a successful update.
/// </summary>
public interface IStackBackupService
{
    /// <summary>
    /// Writes <paramref name="newComposeStream"/> to the stack workspace, records
    /// <paramref name="values"/> as the stack's newest revision, then re-deploys via
    /// <c>docker compose up -d</c>.
    ///
    /// If the deploy step fails the revision is discarded, the previous workspace state is
    /// restored from the backup and the compose command is re-run so the stack returns to its
    /// last known-good state. Old backups exceeding the configured retention count are deleted
    /// on success.
    /// </summary>
    /// <param name="stack">The stack; its project name identifies the workspace.</param>
    /// <param name="newComposeStream">Stream containing the new <c>docker-compose.yml</c> content. Disposed by the caller.</param>
    /// <param name="values">The stack's values after the change.</param>
    /// <param name="reason">Why the revision is recorded.</param>
    /// <param name="packageVersion">Package version in effect after the change; <c>null</c> keeps the stack's.</param>
    /// <param name="networkName">Name of the network the stack is deployed to; empty when detached.</param>
    /// <param name="packageZip">
    /// Package ZIP whose files replace the workspace <c>package_files/</c> directory.
    /// Pass <c>null</c> to keep the current package files (custom stacks).
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="Gaeco.AppOrchestrator.Api.Core.Exceptions.DockerOperationException">
    /// Thrown when <c>docker compose up -d</c> fails even after a backup restore attempt.
    /// </exception>
    Task ApplyWithBackupAsync(
        Stack stack,
        Stream newComposeStream,
        IReadOnlyDictionary<string, string> values,
        StackRevisionReason reason,
        string? packageVersion,
        string networkName,
        Stream? packageZip = null,
        IProgress<ComposeOutputLine>? progress = null,
        CancellationToken ct = default,
        Backups.BackupManifest? takenBackup = null);
}
