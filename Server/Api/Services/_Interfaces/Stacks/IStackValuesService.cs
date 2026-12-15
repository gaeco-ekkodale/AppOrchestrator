// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Domain.Models;

namespace Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;

/// <summary>A stack's values as the API may show them.</summary>
/// <param name="Values">Values that are not secret.</param>
/// <param name="SecretsSet">Names of the secrets that have a value.</param>
public sealed record StackValuesView(Dictionary<string, string> Values, IReadOnlyList<string> SecretsSet);

/// <summary>
/// The values a stack runs with. They live in the database as revisions; the workspace holds
/// no <c>.env</c>.
/// </summary>
public interface IStackValuesService
{
    /// <summary>
    /// Values of the newest revision, secrets decrypted, for the compose run. Empty when the
    /// stack has none. Never hand this to a caller of the API; use <see cref="GetViewAsync"/>.
    /// </summary>
    Task<Dictionary<string, string>> GetCurrentAsync(Stack stack, CancellationToken ct = default);

    /// <summary>The newest values as the API may show them: secrets only by name.</summary>
    Task<StackValuesView> GetViewAsync(Stack stack, CancellationToken ct = default);

    /// <summary>
    /// Values of the stack with this project name; empty for a stack the orchestrator does not
    /// manage.
    /// </summary>
    Task<Dictionary<string, string>> GetCurrentAsync(string projectName, CancellationToken ct = default);

    /// <summary>
    /// Stores <paramref name="values"/> as the stack's newest revision. Call it after the
    /// compose file and env schema are in place: the revision records the file's checksum, and
    /// the schema decides which values are secrets. A secret left out of
    /// <paramref name="values"/> keeps its stored value; an empty one is cleared.
    /// </summary>
    Task<StackRevision> RecordAsync(
        Stack stack,
        StackRevisionReason reason,
        IReadOnlyDictionary<string, string> values,
        string? packageVersion = null,
        CancellationToken ct = default);

    /// <summary>Removes a revision whose change did not go through.</summary>
    Task DiscardAsync(StackRevision revision, CancellationToken ct = default);

    /// <summary>All revisions, newest first.</summary>
    Task<List<StackRevision>> ListAsync(Stack stack, CancellationToken ct = default);

    /// <summary>
    /// True when the compose file no longer matches the checksum of the newest revision, e.g.
    /// because someone edited it on the server.
    /// </summary>
    Task<bool> IsComposeModifiedAsync(Stack stack, CancellationToken ct = default);
}
