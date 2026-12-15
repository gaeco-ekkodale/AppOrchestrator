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
/// The operation the current scope works for, so code deep in a deployment can tell the
/// lifecycle hooks which transaction a compose run belongs to.
/// </summary>
public interface ICurrentOperation
{
    /// <summary><c>null</c> outside an operation.</summary>
    IOperationContext? Context { get; }

    /// <summary>
    /// The transaction id lifecycle hooks see: the operation's own id, or the id of the
    /// interrupted operation it retries. <c>null</c> outside an operation.
    /// </summary>
    Guid? DeploymentId { get; }

    /// <summary>Makes the rest of this scope work for <paramref name="context"/>.</summary>
    void Enter(IOperationContext context, Guid? deploymentId = null);
}
