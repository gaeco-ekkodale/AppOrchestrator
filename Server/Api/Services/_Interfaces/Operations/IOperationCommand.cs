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
/// Marks a payload that can be queued for background execution.
///
/// Commands are plain data on purpose. A closure would be shorter, but it could capture
/// request-scoped services that are disposed the moment the 202 goes out — a bug that only
/// surfaces under load, as an <see cref="ObjectDisposedException"/> far from its cause.
/// </summary>
public interface IOperationCommand;

/// <summary>Starts every stopped container of a stack.</summary>
public record StartStackCommand(string ProjectName) : IOperationCommand;

/// <summary>Stops every running container of a stack without removing it.</summary>
public record StopStackCommand(string ProjectName) : IOperationCommand;

/// <summary>Restarts every container of a stack.</summary>
public record RestartStackCommand(string ProjectName) : IOperationCommand;

/// <summary>One queued item: the operation it reports to, and what to do.</summary>
public record OperationEnvelope(Guid OperationId, IOperationCommand Command);
