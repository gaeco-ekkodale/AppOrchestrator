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

/// <summary>
/// Finds the required fields of a package's env schema that would be left without a value,
/// and the values that fail the checks of their field (type, options, bounds, length, pattern).
///
/// A field counts as filled by a non-empty value of the stack, a secret it already has, a
/// shared variable of its environment, the schema's default, or a generated value. Shared
/// variables and secrets the stack already has are not checked again, nor is a generated value
/// the stack keeps. Run before anything changes, so a bad value is reported instead of a
/// container that does not come up.
/// </summary>
public interface IValuesCompletenessCheck
{
    /// <summary>For a new stack from <paramref name="registry"/>.</summary>
    /// <returns>No problems when the values pass or the package ships no schema.</returns>
    Task<ValuesCheckResult> CheckAsync(
        AppRegistry registry,
        string packageId,
        string version,
        IReadOnlyDictionary<string, string> values,
        string networkName,
        CancellationToken ct = default);

    /// <summary>
    /// For a change to an existing stack. <paramref name="version"/> <c>null</c> keeps the
    /// current one; <paramref name="values"/> <c>null</c> keeps the current values.
    /// </summary>
    Task<ValuesCheckResult> CheckAsync(
        Stack stack,
        string? version,
        IReadOnlyDictionary<string, string>? values,
        string networkName,
        CancellationToken ct = default);
}

/// <summary>A value that fails the checks of its schema field; <see cref="Problem"/> never contains the value.</summary>
public sealed record InvalidValue(string Name, string Problem);

/// <summary>What keeps a stack's values from being deployed.</summary>
public sealed record ValuesCheckResult(IReadOnlyList<string> Missing, IReadOnlyList<InvalidValue> Invalid)
{
    public static ValuesCheckResult None { get; } = new([], []);

    public bool HasProblems => Missing.Count > 0 || Invalid.Count > 0;
}
