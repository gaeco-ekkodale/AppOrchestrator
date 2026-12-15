// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.AppOrchestrator.Api.Services._Interfaces.Stacks;

namespace Gaeco.AppOrchestrator.Api.Shared.Utils;

public static class MissingValues
{
    /// <summary>The message for required fields that would stay empty, naming each one.</summary>
    public static string Describe(string what, IReadOnlyList<string> missing)
        => $"'{what}' is missing required values: {string.Join(", ", missing)}.";

    /// <summary>The message for missing and invalid values, naming each one.</summary>
    public static string Describe(string what, ValuesCheckResult result)
    {
        var parts = new List<string>();
        if (result.Missing.Count > 0)
            parts.Add(Describe(what, result.Missing));
        if (result.Invalid.Count > 0)
            parts.Add($"'{what}' has invalid values: {string.Join("; ", result.Invalid.Select(i => $"{i.Name}: {i.Problem}"))}.");
        return string.Join(" ", parts);
    }
}
