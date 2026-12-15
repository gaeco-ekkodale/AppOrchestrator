// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Shared.DTOs;

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Operations;

/// <summary>
/// Stores every change of an operation, in the order it happened.
///
/// Fire and forget: the registry calls it under no lock and never waits for the database,
/// so a slow or unreachable database cannot stall a deployment.
/// </summary>
public interface IOperationJournal
{
    /// <param name="operation">The operation as it is now.</param>
    /// <param name="log">Transcript to keep with it; <c>null</c> keeps none.</param>
    void Record(OperationDTO operation, IReadOnlyList<OperationLogLine>? log = null);
}
