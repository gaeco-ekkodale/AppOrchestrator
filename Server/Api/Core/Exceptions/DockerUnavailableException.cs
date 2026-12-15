// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Core.Exceptions;

/// <summary>
/// Thrown when the Docker daemon itself cannot be reached (socket gone, connection reset,
/// request timed out). Maps to HTTP 503 — the orchestrator is fine, its dependency is not.
/// </summary>
public class DockerUnavailableException(string dockerMessage, Exception? inner = null)
    : Exception($"Docker daemon is unreachable: {dockerMessage}", inner);
