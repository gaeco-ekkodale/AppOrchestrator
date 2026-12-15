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
/// Thrown when Docker reports that a container, image or network does not exist.
/// Maps to HTTP 404 and carries Docker's original wording.
/// </summary>
public class DockerResourceNotFoundException(string message, Exception? inner = null)
    : Exception(message, inner);
