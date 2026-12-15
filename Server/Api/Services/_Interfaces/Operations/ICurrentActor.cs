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
/// Who the current work is done for. In a request that is the signed-in user; in an
/// operation it is whoever started the operation.
/// </summary>
public interface ICurrentActor
{
    /// <summary>The user name, or <c>null</c> when unknown (system work, auth switched off).</summary>
    string? Name { get; }

    /// <summary>Makes the rest of this scope act for <paramref name="name"/>.</summary>
    void ActAs(string? name);
}
