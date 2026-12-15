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
/// Thrown when the host-side path for a workspace bind-mount cannot be resolved.
/// <para>
/// Deliberately NOT derived from <see cref="InvalidOperationException"/>: the stack endpoints
/// catch that type and translate it to 409 Conflict, which is the wrong answer for a mount
/// misconfiguration. This one maps to 500.
/// </para>
/// </summary>
public class HostPathResolutionException(string message, Exception? inner = null)
    : Exception(message, inner);
