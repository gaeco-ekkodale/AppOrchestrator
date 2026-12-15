// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.AppOrchestrator.Api.Shared.DTOs;

/// <summary>
/// Detailed stack response including resolved environment configuration and live container state.
/// </summary>
public class StackDetailsDTO : StackDTO
{
    /// <summary>
    /// The stack's values that are not secret. Secrets are never returned; see
    /// <see cref="SecretsSet"/>.
    /// </summary>
    public Dictionary<string, string>? EnvConfig { get; set; } = [];

    /// <summary>
    /// Names of the secrets that have a value. Leave a secret out of an update to keep it;
    /// send an empty value to clear it.
    /// </summary>
    public List<string> SecretsSet { get; set; } = [];

    /// <summary>
    /// True when the compose file in the workspace no longer matches the one the current
    /// values were applied with, e.g. because it was edited on the server.
    /// </summary>
    public bool ComposeModified { get; set; }

    /// <summary>
    /// True when a lifecycle hook hands out credentials to the stack's containers that can be
    /// renewed (<c>POST stacks/{projectName}/credentials/renew</c>).
    /// </summary>
    public bool CanRenewCredentials { get; set; }

}
