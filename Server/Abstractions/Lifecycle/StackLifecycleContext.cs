// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Abstractions.Lifecycle;

/// <summary>
/// What happened to the stack.
///
/// Every value here is raised somewhere. Cloning is absent on purpose: a clone copies a
/// workspace and writes a row, it runs no compose command, so nothing outside the
/// orchestrator has changed yet.
/// </summary>
public enum StackLifecycleTrigger
{
    /// <summary>Deployed for the first time.</summary>
    Created,

    /// <summary>Re-deployed because its own definition changed - version, compose, variables.</summary>
    Updated,

    /// <summary>Re-deployed unchanged, to pick up its environment's shared variables.</summary>
    Redeployed,

    /// <summary>Containers, workspace and row are gone.</summary>
    Deleted
}

/// <summary>
/// How a hook says what it is doing while the user watches.
///
/// Deliberately a shape of its own rather than the host's operation context: a module that
/// takes a dependency on how the core tracks operations is no longer separable from it.
/// </summary>
public interface IStackLifecycleReporter
{
    /// <summary>Short, user-facing, shown as-is while the step runs.</summary>
    void Report(string step);

    /// <summary>Appends a line to the operation's transcript.</summary>
    /// <param name="stream"><c>stdout</c> or <c>stderr</c>.</param>
    /// <param name="text">The line, without a trailing newline.</param>
    void Log(string stream, string text);

    /// <summary>
    /// Something the user should know although the operation succeeds, e.g. a follow-up step
    /// that will be retried. Kept with the operation's outcome.
    /// </summary>
    void Warn(string message) => Log("stderr", message);
}

/// <summary>
/// Everything a hook is told about the stack that just changed.
///
/// A record of plain values, so the host is free to dispose whatever produced them the
/// moment the hook returns.
/// </summary>
/// <param name="DockerProjectName">The compose project name, unique per orchestrator.</param>
/// <param name="StackName">The name the user gave the stack.</param>
/// <param name="NetworkName">The environment the stack belongs to, empty when it has none.</param>
/// <param name="Trigger">What happened.</param>
/// <param name="Reporter">Where to say what the hook is doing.</param>
/// <param name="PackageId">The registry package the stack was installed from; <c>null</c> for a custom stack.</param>
public sealed record StackLifecycleContext(
    string DockerProjectName,
    string StackName,
    string NetworkName,
    StackLifecycleTrigger Trigger,
    IStackLifecycleReporter Reporter,
    string? PackageId = null);

/// <summary>
/// One stack within a deployment transaction.
/// </summary>
/// <param name="OperationId">
/// Identifies the transaction. The same for every before-deploy of one operation and for the
/// success or failure that ends it; a retried operation keeps it.
/// </param>
/// <param name="DockerProjectName">The compose project name, unique per orchestrator.</param>
/// <param name="StackName">The name the user gave the stack.</param>
/// <param name="NetworkName">The environment the stack belongs to, empty when it has none.</param>
/// <param name="PackageId">The registry package the stack was installed from; <c>null</c> for a custom stack.</param>
/// <param name="Services">
/// Per compose service its labels, with variables resolved. Filled for a before-deploy, empty
/// for the end of a transaction and for a renewal.
/// </param>
/// <param name="Reporter">Where to say what the hook is doing.</param>
/// <param name="PackageFilesPath">
/// The directory with the files the package declares (<c>packageFiles</c> in its manifest), as unpacked into the
/// stack's workspace. Set for a before-deploy; <c>null</c> otherwise and for a custom stack.
/// </param>
public sealed record StackDeployment(
    Guid OperationId,
    string DockerProjectName,
    string StackName,
    string NetworkName,
    string? PackageId,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Services,
    IStackLifecycleReporter Reporter,
    string? PackageFilesPath = null);
