// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Abstractions.Environments;

/// <summary>
/// Takes part when an environment is created, e.g. to set up what the environment needs
/// outside Docker. A failure does not undo the environment: it is reported as a notice of the
/// environment under <see cref="Name"/>.
/// </summary>
public interface IEnvironmentLifecycleHook
{
    string Name { get; }

    Task OnEnvironmentCreatedAsync(string environment, CancellationToken ct);
}
