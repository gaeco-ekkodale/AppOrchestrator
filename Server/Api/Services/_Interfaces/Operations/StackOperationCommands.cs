// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

/// <summary>
/// Deploys a stack that has already been reserved in the database.
/// </summary>
/// <param name="ProjectName">Docker Compose project name the reservation created.</param>
/// <param name="Request">The parameters the reservation was made with.</param>
public record ProvisionRegistryStackCommand(
    string ProjectName,
    CreateStackFromRegistryCommand Request) : IOperationCommand;

/// <summary>
/// Deploys a custom stack that has already been reserved in the database.
/// </summary>
/// <param name="ProjectName">Docker Compose project name the reservation created.</param>
/// <param name="Request">The parameters the reservation was made with.</param>
public record ProvisionCustomStackCommand(
    string ProjectName,
    CreateCustomStackCommand Request) : IOperationCommand;

/// <summary>
/// Applies a partial update: rename, version bump, environment or network change.
/// </summary>
/// <param name="ProjectName">Docker Compose project name at the time the update was queued.</param>
/// <param name="Request">The fields to change.</param>
public record UpdateStackCommandEnvelope(
    string ProjectName,
    UpdateStackCommand Request) : IOperationCommand;

/// <summary>Replaces compose content and environment of a custom stack.</summary>
/// <param name="ProjectName">Docker Compose project name.</param>
/// <param name="Request">The new compose content and environment.</param>
public record UpdateStackComposeCommandEnvelope(
    string ProjectName,
    UpdateStackComposeCommand Request) : IOperationCommand;

/// <summary>Removes a stack: containers, workspace and database row.</summary>
public record DeleteStackCommand(string ProjectName) : IOperationCommand;

/// <summary>Removes a stack's containers and its named volumes, keeping the stack itself.</summary>
public record DeleteStackVolumesCommand(string ProjectName) : IOperationCommand;

/// <summary>
/// Re-applies a stack's workspace so it picks up the environment's current shared variables.
/// </summary>
/// <param name="ProjectName">Docker Compose project name.</param>
/// <param name="ForceRecreate">Recreate containers even when compose sees no reason to.</param>
/// <param name="StripSharedVariablesFromEnv">
/// Delete the copies of the environment's variables that older clients wrote into the stack's
/// <c>.env</c>, for the ones whose value still matches. Off by default: silently removing
/// entries from a file the user may have edited is not something to do unasked.
/// </param>
public record RedeployStackCommand(
    string ProjectName,
    bool ForceRecreate,
    bool StripSharedVariablesFromEnv = false) : IOperationCommand;

/// <summary>
/// Asks the lifecycle hooks for new credentials of a stack, then redeploys it so its
/// containers start with them.
/// </summary>
public record RenewCredentialsCommand(string ProjectName) : IOperationCommand;

/// <summary>
/// Deploys again what an interrupted operation left open, under the transaction id the
/// lifecycle hooks already know.
/// </summary>
/// <param name="InterruptedOperationId">The interrupted operation.</param>
public record ResumeDeploymentCommand(Guid InterruptedOperationId) : IOperationCommand;
